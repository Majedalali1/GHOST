using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace GameHUD;

public sealed record ReleaseInfo(Version Version, string Tag, string Notes, string AssetUrl, long Size, string? Sha256, string PageUrl);

/// <summary>
/// Updates from the project's GitHub Releases: when a newer release with a GameHUD.exe is published,
/// the app offers it; on "yes" it downloads it, checks it, swaps the exe and restarts.
/// </summary>
public static class Updater
{
    public const string Repo = "Majedalali1/GHOST";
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
            return new ReleaseInfo(v, tag, root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                a.GetProperty("browser_download_url").GetString()!, a.GetProperty("size").GetInt64(),
                digest?.StartsWith("sha256:") == true ? digest[7..] : null, root.GetProperty("html_url").GetString() ?? "");
        }
        return null;
    }

    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    /// <summary>Downloads, verifies and installs the update, then starts the new version. Returns an error, or null on success.</summary>
    public static async Task<string?> Install(ReleaseInfo r, IProgress<double> progress, bool downloadOnly = false)
    {
        string exe = Environment.ProcessPath ?? "";
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return "ما لقيت مكان البرنامج.";
        string dir = Path.Combine(Path.GetTempPath(), "GameHUD-update");
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, "GameHUD.exe");

        using (var http = NewClient())
        using (var resp = await http.GetAsync(r.AssetUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            await using var src = await resp.Content.ReadAsStreamAsync();
            await using var dst = File.Create(tmp);
            var buf = new byte[128 * 1024];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n));
                done += n;
                progress.Report(r.Size > 0 ? (double)done / r.Size : 0);
            }
        }

        // Make sure we got exactly what was published.
        if (new FileInfo(tmp).Length != r.Size) return "الملف ما نزل كامل، جرّب كمان مرة.";
        if (r.Sha256 != null)
        {
            await using var f = File.OpenRead(tmp);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(f));
            if (!hash.Equals(r.Sha256, StringComparison.OrdinalIgnoreCase)) return "الملف اللي نزل مش مطابق للنسخة المنشورة، ما ركّبته.";
        }

        if (downloadOnly) return null; // checks only (used by --updatetest)

        // A running exe can be renamed but not overwritten: move it aside, put the new one in its place.
        string old = Path.Combine(Path.GetDirectoryName(exe)!, "GameHUD.old.exe");
        try { File.Delete(old); } catch { }
        File.Move(exe, old);
        try { File.Move(tmp, exe); }
        catch (Exception ex) { File.Move(old, exe); return "ما قدرت بدّل الملف: " + ex.Message; }

        // The new copy waits for this one to close before it starts.
        Process.Start(new ProcessStartInfo(exe, $"--wait-pid {Environment.ProcessId} --updated") { UseShellExecute = true });
        return null;
    }
}
