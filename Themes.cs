using System.Text.RegularExpressions;

namespace GameHUD;

/// <summary>A named set of colours: what differs from the app's own, for the dark and the light look each.</summary>
public sealed class UserTheme
{
    public string Name { get; set; } = "";
    public Dictionary<string, string> Dark { get; set; } = new();
    public Dictionary<string, string> Light { get; set; } = new();

    public UserTheme Copy(string? name = null) => new() { Name = name ?? Name, Dark = new(Dark), Light = new(Light) };

    /// <summary>The same colours on screen, whatever the name.</summary>
    public bool SameColors(UserTheme other) => Same(Dark, other.Dark, true) && Same(Light, other.Light, false);

    static bool Same(Dictionary<string, string> a, Dictionary<string, string> b, bool dark) =>
        Themes.Keys.All(k => App.ColorIn(a, k, dark) == App.ColorIn(b, k, dark));

    /// <summary>Leaves only known parts with real colours, and a name fit to show.</summary>
    public UserTheme Clean()
    {
        static Dictionary<string, string> C(Dictionary<string, string>? d) => (d ?? new()).Where(c => App.IsThemeColor(c.Key, c.Value)).ToDictionary(c => c.Key, c => c.Value.ToUpperInvariant());
        return new() { Name = Themes.CleanName(Name), Dark = C(Dark), Light = C(Light) };
    }
}

/// <summary>Ready-made themes, and the short code a theme is shared as.</summary>
public static class Themes
{
    /// <summary>The order is part of the code's format: only ever add at the end (at most 16).</summary>
    public static readonly string[] Keys = { "Accent", "Accent2", "Bg", "Side", "Card", "Card2", "Hover", "Stroke", "Text", "Dim", "Warn", "Danger" };

    public static readonly UserTheme[] Ready =
    {
        new() { Name = "Vitrio" },
        Fill(new() { Name = Tr("بنفسجي") }),
        Family(Tr("زمرد"), "#22C55E", "#15803D"),
        Family(Tr("محيط"), "#0EA5E9", "#0369A1"),
        Family(Tr("جمر"), "#F97316", "#C2410C"),
        Family(Tr("ياقوت"), "#E11D48", "#BE123C"),
        Family(Tr("ذهب"), "#EAB308", "#A16207"),
        Family(Tr("ورد"), "#EC4899", "#BE185D"),
        Family(Tr("فحم"), "#E5E7EB", "#27272A"),
        new()
        {
            // For OLED screens: black is off.
            Name = Tr("أسود كامل"),
            Dark = new() { ["Bg"] = "#000000", ["Side"] = "#000000", ["Card"] = "#0B0C0E", ["Card2"] = "#16181C", ["Hover"] = "#202329", ["Stroke"] = "#1D2026" },
        },
    };

    /// <summary>A theme from before the colours of 3.0, complete: what it left to the app were the colours of that time.</summary>
    public static UserTheme Fill(UserTheme t)
    {
        foreach (var (key, was) in App.Classic) { t.Dark.TryAdd(key, was.Dark); t.Light.TryAdd(key, was.Light); }
        return t;
    }

    static UserTheme Family(string name, string dark, string light) => new() { Name = name, Dark = App.Tint(dark, true), Light = App.Tint(light, false) };

    public static string CleanName(string? name)
    {
        var chars = (name ?? "").Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format);
        string s = Regex.Replace(new string(chars.ToArray()), @"\s+", " ").Trim();
        if (s.Length > 30) s = s[..(char.IsHighSurrogate(s[29]) ? 29 : 30)].Trim();
        return s == "" ? Tr("ثيم") : s;
    }

    /// <summary>The name, with a number behind it when it's taken.</summary>
    public static string FreeName(string name, IEnumerable<UserTheme> taken)
    {
        string free = name;
        for (int i = 2; taken.Any(t => t.Name == free); i++) free = $"{name} ({i})";
        return free;
    }

    const string Prefix = "VT1-", Before = "GH1-"; // GH1: up to 2.3

    /// <summary>The whole theme as one short word, to send in a chat.</summary>
    public static string ToCode(UserTheme theme)
    {
        var t = theme.Clean();
        var b = new List<byte>();
        foreach (var set in new[] { t.Dark, t.Light })
        {
            int mask = 0;
            for (int i = 0; i < Keys.Length; i++) if (set.ContainsKey(Keys[i])) mask |= 1 << i;
            b.Add((byte)mask); b.Add((byte)(mask >> 8));
        }
        foreach (var set in new[] { t.Dark, t.Light })
            foreach (var k in Keys)
                if (set.TryGetValue(k, out var hex)) b.AddRange(Convert.FromHexString(hex[1..]));
        b.AddRange(System.Text.Encoding.UTF8.GetBytes(t.Name));
        b.AddRange(Check(b));
        return Prefix + Convert.ToBase64String(b.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    static byte[] Check(List<byte> b) => System.Security.Cryptography.SHA256.HashData(b.ToArray())[..2];

    /// <summary>A theme from pasted text (the code may have words around it), or null when it isn't one or was cut.</summary>
    public static UserTheme? FromCode(string text)
    {
        var m = Regex.Match(text ?? "", $"({Prefix}|{Before})([A-Za-z0-9_-]{{8,400}})");
        if (!m.Success) return null;
        try
        {
            string s = m.Groups[2].Value.Replace('-', '+').Replace('_', '/');
            var b = Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '=')).ToList();
            if (b.Count < 6 || !Check(b.GetRange(0, b.Count - 2)).SequenceEqual(b.Skip(b.Count - 2))) return null;
            b.RemoveRange(b.Count - 2, 2);
            int at = 4;
            var t = new UserTheme();
            foreach (var (set, mask) in new[] { (t.Dark, b[0] | b[1] << 8), (t.Light, b[2] | b[3] << 8) })
                for (int i = 0; i < 16; i++)
                {
                    if ((mask & 1 << i) == 0) continue;
                    if (i < Keys.Length) set[Keys[i]] = $"#{b[at]:X2}{b[at + 1]:X2}{b[at + 2]:X2}"; // a part only a newer version knows: skip it
                    at += 3;
                }
            t.Name = System.Text.Encoding.UTF8.GetString(b.Skip(at).ToArray());
            return m.Groups[1].Value == Before ? Fill(t.Clean()) : t.Clean();
        }
        catch { return null; }
    }
}
