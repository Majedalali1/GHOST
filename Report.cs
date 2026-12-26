using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GameHUD;

/// <summary>
/// A problem written up for the project's page: what the person says, the versions, and the last error the program noted.
/// Nothing goes out by itself; the page opens with it filled in, and the person sends it or not.
/// </summary>
public static class Report
{
    /// <summary>GitHub turns down addresses over 8 KB, and every Arabic letter takes six of them.</summary>
    const int LinkMax = 7000;

    public static string LogPath => Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "error.log");

    /// <summary>The last error in the log without anything about its owner, or "".</summary>
    public static string LastError(string log)
    {
        try
        {
            using var f = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            f.Seek(-Math.Min(f.Length, 64 * 1024), SeekOrigin.End);
            string end = new StreamReader(f, Encoding.UTF8).ReadToEnd().ReplaceLineEndings("\n");
            // an entry starts with its time: "[2026-12-26 03:11:00Z]", or without the brackets from the fan guard
            var starts = Regex.Matches(end, @"^\[?\d{4}-\d\d-\d\d \d\d:\d\d:\d\d", RegexOptions.Multiline);
            return starts.Count == 0 ? "" : Cut(Clean(end[starts[^1].Index..].Trim()), 1500);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Takes out folders, the names of the person and the PC, network addresses, e-mails and keys.</summary>
    public static string Clean(string text) => Clean(text, Environment.UserName, Environment.MachineName);

    public static string Clean(string text, params string[] names)
    {
        text = Regex.Replace(text, @"https?://([^/\s?""']+)[^\s""']*", m => m.Groups[1].Value.Contains("trycloudflare") ? "…" : m.Groups[1].Value);
        text = Regex.Replace(text, @"[\w.+-]+@[\w-]+(?:\.[\w-]+)+", "…");
        text = Regex.Replace(text, @"(?:[A-Za-z]:|\\\\[^\\\s""']+)\\(?:[^\\/:*?""'<>|\r\n]+\\)*", @"…\");
        text = Regex.Replace(text, @"(?<![\d.=])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])", "…");
        text = Regex.Replace(text, @"(?<![\w:])(?:[0-9A-Fa-f]{0,4}:){3,7}[0-9A-Fa-f]{0,4}(?![\w:])", "…");
        text = Regex.Replace(text, @"(?<![\w-])(?=[\w-]*\d)(?=[\w-]*[A-Za-z])[\w-]{32,}", "…");
        foreach (var n in names.Where(n => n.Length > 2)) text = Regex.Replace(text, $@"(?<!\w){Regex.Escape(n)}(?!\w)", "…", RegexOptions.IgnoreCase);
        return text;
    }

    /// <summary>The whole report as it's sent.</summary>
    public static string Write(string words, string pc, string error)
    {
        var v = Environment.OSVersion.Version;
        string about = $"Vitrio {Updater.Current.ToString(3)}, Windows {(v.Build >= 22000 ? 11 : 10)} ({v.Build}), {Lang.Code}\n{pc}";
        return string.Join("\n\n", new[] { words.Trim(), about, error == "" ? "" : $"```\n{error}\n```" }.Where(p => p != ""));
    }

    /// <summary>The page where it's sent, with the report in it; a long one is shortened, the error first.</summary>
    public static string Link(string words, string pc, string error)
    {
        words = words.Trim();
        string first = words.Split('\n')[0].Trim();
        string title = first == "" ? $"Vitrio {Updater.Current.ToString(3)}" : Cut(first, 70);
        string To() => $"https://github.com/{Updater.Repo}/issues/new?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(Write(words, pc, error))}";
        while (To().Length > LinkMax && error.Length > 200) error = Cut(error, error.Length * 3 / 4);
        while (To().Length > LinkMax && words.Length > 100) words = Cut(words, words.Length * 3 / 4);
        return To();
    }

    static string Cut(string s, int max)
    {
        if (s.Length <= max) return s;
        if (char.IsHighSurrogate(s[max - 1])) max--;
        return s[..max].TrimEnd() + "…";
    }
}
