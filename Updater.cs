using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameHUD;

/// <summary>One line of a release's notes: the words in bold it starts with, and the rest.</summary>
public sealed record NewsLine(string Title, string Text);

public sealed record ReleaseInfo(Version Version, string Tag, string Notes, string AssetUrl, long Size, string? Sha256, string PageUrl)
{
    /// <summary>What each version since this copy brought, the newest first, in the program's language where the notes have it.</summary>
    public IReadOnlyList<(string Version, IReadOnlyList<NewsLine> Lines)> News { get; init; } = Array.Empty<(string, IReadOnlyList<NewsLine>)>();
}

/// <summary>
/// Updates from the project's GitHub Releases: when a newer release with a GameHUD.exe is published,
/// the app offers it; on "yes" it downloads it, checks it, swaps the exe and restarts.
/// </summary>
public static class Updater
{
    public const string Repo = "Majedalali1/Vitrio";
    public static Version Current => Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0);

    static HttpClient NewClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"GameHUD/{Current}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>The latest release if it's newer than this copy, else null.</summary>
    public static async Task<ReleaseInfo?> Check(bool evenIfNotNewer = false)
    {
        using var http = NewClient();
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
        var root = doc.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v) || (!evenIfNotNewer && Normalize(v) <= Normalize(Current))) return null;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            string name = a.GetProperty("name").GetString() ?? "";
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            string? digest = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            string notes = Body(root);
            return new ReleaseInfo(v, tag, notes, a.GetProperty("browser_download_url").GetString()!, a.GetProperty("size").GetInt64(),
                digest?.StartsWith("sha256:") == true ? digest[7..] : null, root.GetProperty("html_url").GetString() ?? "") { News = await NewsSince(http, v, notes) };
        }
        return null;
    }

    static string Body(JsonElement release) => release.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";

    /// <summary>The news of every version between this copy and the one on offer; only of that one if GitHub's list can't be read.</summary>
    static async Task<IReadOnlyList<(string, IReadOnlyList<NewsLine>)>> NewsSince(HttpClient http, Version offered, string notes)
    {
        var all = new List<(Version V, string Notes)>();
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases?per_page=30"));
            foreach (var r in doc.RootElement.EnumerateArray())
                if (!r.GetProperty("draft").GetBoolean() && !r.GetProperty("prerelease").GetBoolean() && Version.TryParse((r.GetProperty("tag_name").GetString() ?? "").TrimStart('v', 'V'), out var v)
                    && Normalize(v) > Normalize(Current) && Normalize(v) < Normalize(offered)) all.Add((v, Body(r)));
        }
        catch { }
        return all.OrderByDescending(x => x.V).Prepend((V: offered, Notes: notes)).Select(x => (x.V.ToString(x.V.Build > 0 ? 3 : 2), WhatsNew(x.Notes, Code))).Where(x => x.Item2.Count > 0).ToList();
    }

    /// <summary>The points of a release's notes that are in this language. Without any, those in the nearest one it has.</summary>
    internal static IReadOnlyList<NewsLine> WhatsNew(string notes, string language)
    {
        var parts = new List<(string Head, List<NewsLine> Lines)> { ("", new()) };
        foreach (var raw in notes.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('#') || line == "---") parts.Add((line.TrimStart('#', ' '), new()));
            else if (Regex.Match(line, @"^[-*•]\s+(?:\*\*(.+?)\*\*)?(.*)$") is { Success: true } m) parts[^1].Lines.Add(new(Plain(m.Groups[1].Value), Plain(m.Groups[2].Value)));
        }
        parts.RemoveAll(p => p.Lines.Count == 0);
        const string dialect = "الجديد بنسخة", formal = "الجديد في الإصدار", english = "New in"; // how a language's part of the notes begins
        foreach (string head in language switch { English => new[] { english }, Formal => new[] { formal, dialect }, _ => new[] { dialect, formal } })
            if (parts.FirstOrDefault(p => p.Head.StartsWith(head)) is { Lines: { } lines }) return lines;
        return parts.Count > 0 ? parts[0].Lines : new List<NewsLine>();
    }

    static string Plain(string t) => Regex.Replace(t, @"\[([^\]]+)\]\([^)]*\)", "$1").Replace("**", "").Replace("`", "");

    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    /// <summary>Downloads a file. When the line breaks it goes on from where it stopped, and gives up only after a few breaks in a row that brought nothing.</summary>
    internal static async Task<int> Fetch(string url, long size, string file, IProgress<double> progress)
    {
        using var http = NewClient();
        await using var dst = File.Create(file);
        var buf = new byte[128 * 1024];
        int breaks = 0;
        for (int empty = 0; ;)
        {
            long before = dst.Position;
            try
            {
                using var ask = new HttpRequestMessage(HttpMethod.Get, url);
                if (before > 0) ask.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(before, null);
                using var resp = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                if (before > 0 && resp.StatusCode != System.Net.HttpStatusCode.PartialContent) { dst.SetLength(0); before = 0; } // sent whole again
                await using var src = await resp.Content.ReadAsStreamAsync();
                while (true)
                {
                    using var quiet = new CancellationTokenSource(TimeSpan.FromSeconds(45)); // a line that went silent is a broken one
                    int n = await src.ReadAsync(buf, quiet.Token);
                    if (n == 0) break;
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    progress.Report(size > 0 ? (double)dst.Position / size : 0);
                }
                if (size <= 0 || dst.Position >= size) return breaks;
            }
            catch (Exception ex) when (empty < 5 && (ex is IOException or OperationCanceledException || ex is HttpRequestException { StatusCode: null or >= System.Net.HttpStatusCode.InternalServerError })) { }
            breaks++;
            empty = dst.Position > before ? 0 : empty + 1;
            if (empty > 5) return breaks; // the size check says the rest
            await Task.Delay(TimeSpan.FromSeconds(1 + 2 * empty));
        }
    }

    /// <summary>Downloads, verifies and installs the update, then starts the new version. Returns an error, or null on success.</summary>
    public static async Task<string?> Install(ReleaseInfo r, IProgress<double> progress, bool downloadOnly = false)
    {
        string exe = Environment.ProcessPath ?? "";
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return Tr("ما لقيت مكان البرنامج.");
        string dir = Path.Combine(Path.GetTempPath(), "GameHUD-update");
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, "GameHUD.exe");

        await Fetch(r.AssetUrl, r.Size, tmp, progress);

        // Make sure we got exactly what was published.
        if (new FileInfo(tmp).Length != r.Size) return Tr("الملف ما نزل كامل، جرّب كمان مرة.");
        if (r.Sha256 != null)
        {
            await using var f = File.OpenRead(tmp);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(f));
            if (!hash.Equals(r.Sha256, StringComparison.OrdinalIgnoreCase)) return Tr("الملف اللي نزل مش مطابق للنسخة المنشورة، ما ركّبته.");
        }

        if (downloadOnly) return null; // checks only (used by --updatetest)

        // A running exe can be renamed but not overwritten: move it aside, put the new one in its place.
        string old = Path.Combine(Path.GetDirectoryName(exe)!, "GameHUD.old.exe");
        try { File.Delete(old); } catch { }
        File.Move(exe, old);
        try { File.Move(tmp, exe); }
        catch (Exception ex) { File.Move(old, exe); return Tr("ما قدرت بدّل الملف: ") + ex.Message; }

        // The new copy waits for this one to close before it starts.
        Process.Start(new ProcessStartInfo(exe, $"--wait-pid {Environment.ProcessId} --updated") { UseShellExecute = true });
        return null;
    }
}
