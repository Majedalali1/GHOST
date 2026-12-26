global using static GameHUD.Lang;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Markup;

namespace GameHUD;

/// <summary>
/// The program's language. Every text is written in the code in the Syrian dialect, inside Tr("…") or Tf($"…"); the other languages are
/// tables from that text to theirs (Languages/*.json). A text that's missing from a table is shown as it was written.
/// The language is read once: changing it starts the program again.
/// </summary>
public static class Lang
{
    public const string Dialect = "ar", Formal = "fus", English = "en";
    public static readonly (string Id, string Name)[] All = { (Dialect, "عربي (عامي)"), (Formal, "العربية الفصحى"), (English, "English") };

    /// <summary>Texts asked for that the table doesn't have (kept only while testing).</summary>
    public static readonly ConcurrentDictionary<string, byte>? Missing = Environment.GetEnvironmentVariable("GAMEHUD_LANG") != null ? new() : null;

    public static readonly string Code = Find();
    static readonly Dictionary<string, string>? Words = Load(Code);

    public static bool Rtl => Code != English;
    public static FlowDirection Dir => Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    /// <summary>Where a number under its label goes: across from it in Arabic, right under it in English.</summary>
    public static HorizontalAlignment NumSide => Rtl ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    /// <summary>For the names of days and months.</summary>
    public static readonly CultureInfo Dates = CultureInfo.GetCultureInfo(Code == English ? "en-GB" : "ar-SY");

    /// <summary>For comparing what someone types: the same Arabic word is written with a hamza or without, with ة or ه, with ى or ي.</summary>
    public static string Plain(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"[\u064B-\u0652\u0640]", "").Replace('أ', 'ا').Replace('إ', 'ا').Replace('آ', 'ا').Replace('ؤ', 'و').Replace('ئ', 'ي').Replace('ة', 'ه').Replace('ى', 'ي').ToLowerInvariant();

    public static string Tr(string text)
    {
        if (Words == null) return text;
        if (Words.TryGetValue(text, out var t)) return t;
        Missing?.TryAdd(text, 0);
        return text;
    }

    public static string Tf(FormattableString text)
    {
        if (Words == null) return text.ToString();
        if (Words.TryGetValue(text.Format, out var t)) return string.Format(CultureInfo.CurrentCulture, t, text.GetArguments());
        Missing?.TryAdd(text.Format, 0);
        return text.ToString();
    }

    static string Find()
    {
        if (Environment.GetEnvironmentVariable("GAMEHUD_LANG") is { } set && All.Any(l => l.Id == set)) return set;
        try
        {
            // Not from Settings: its own texts may be what is asking.
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameHUD", "settings.json");
            if (File.Exists(file))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file), new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                // Anyone who had the program before it spoke other languages goes on as they were.
                return doc.RootElement.TryGetProperty(nameof(Settings.Language), out var l) && All.Any(x => x.Id == l.GetString()) ? l.GetString()! : Dialect;
            }
        }
        catch { return Dialect; }
        // New here: Arabic for anyone whose Windows is in Arabic or who types it, English for the rest.
        try
        {
            if (CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "ar" || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" || CultureInfo.GetCultureInfo(RegionLanguage()).TwoLetterISOLanguageName == "ar"
                || System.Windows.Forms.InputLanguage.InstalledInputLanguages.Cast<System.Windows.Forms.InputLanguage>().Any(l => l.Culture.TwoLetterISOLanguageName == "ar")) return Dialect;
        }
        catch { return Dialect; }
        return English;
    }

    static string RegionLanguage() => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\International", "LocaleName", null) as string ?? "";

    /// <summary>A language's table, or null for the one the program is written in.</summary>
    public static Dictionary<string, string>? Load(string code)
    {
        if (code == Dialect) return null;
        using var s = typeof(Lang).Assembly.GetManifestResourceStream("lang/" + code + ".json");
        return s == null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(s);
    }
}

/// <summary>A text in XAML: {g:Tr 'النص'}.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension(string text) => Text = text;
    [ConstructorArgument("text")] public string Text { get; set; }
    public override object ProvideValue(IServiceProvider services) => Lang.Tr(Text);
}
