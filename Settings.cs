using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace GameHUD;

public enum DisplayMode { Auto, Always, Off }

public sealed class Settings
{
    public DisplayMode Mode { get; set; } = DisplayMode.Auto;
    public bool Details { get; set; }
    public string Corner { get; set; } = "TopLeft";
    public double Scale { get; set; } = 1.0;
    public double BackgroundOpacity { get; set; } = 0.55;
    public string PingHost { get; set; } = "1.1.1.1";
    /// <summary>"Auto" = ping the game's own server while playing (PingHost otherwise); "Fixed" = always PingHost.</summary>
    public string PingMode { get; set; } = "Auto";
    public int PingWarnMs { get; set; } = 200;
    /// <summary>Warn when FPS stays under this (0 = off).</summary>
    public int FpsWarn { get; set; } = 60;
    /// <summary>Process names (no .exe, lower case) that always count as a game, e.g. windowed games.</summary>
    public List<string> AlwaysShow { get; set; } = new();
    /// <summary>Process names that never count as a game, even fullscreen.</summary>
    public List<string> NeverShow { get; set; } = new();
    public bool FirstRun { get; set; } = true;
    /// <summary>What the program speaks (see Lang): "ar", "fus" or "en". Read by Lang itself, before anything else.</summary>
    public string Language { get; set; } = "";

    /// <summary>"Vertical" (rows) or "Horizontal" (one bar).</summary>
    public string Layout { get; set; } = "Vertical";
    public bool ShowFps { get; set; } = true;
    public bool ShowGpu { get; set; } = true;
    public bool ShowCpu { get; set; } = true;
    public bool ShowNet { get; set; } = true;
    /// <summary>Battery row (mouse, controller…) under the FPS.</summary>
    public bool ShowBattery { get; set; } = true;
    /// <summary>Warn once when a device's battery gets low.</summary>
    public bool BatteryAlert { get; set; } = true;
    /// <summary>Lightning across the PC's lights (via OpenRGB) when Windows starts.</summary>
    public bool WelcomeLight { get; set; } = true;
    /// <summary>Master switch for the desktop widgets.</summary>
    public bool ShowWidget { get; set; } = true;
    /// <summary>Position of the single 1.7 widget (moved into Widgets on first load).</summary>
    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    public List<WidgetConfig> Widgets { get; set; } = new();
    /// <summary>The widget list has been set up once (so deleting every widget sticks).</summary>
    public bool WidgetsInit { get; set; }
    public HudColors Colors { get; set; } = new();

    // ---- Graphics card tuning (power, clocks, fans) ----
    public List<GpuProfile> GpuProfiles { get; set; } = GpuProfile.Defaults();
    /// <summary>The profile open in the editor.</summary>
    public int GpuSelected { get; set; } = 1;
    /// <summary>The profile on the card (-1 = the card's own settings).</summary>
    public int GpuActive { get; set; } = -1;
    /// <summary>Put GpuActive back on the card when Windows starts.</summary>
    public bool GpuApplyAtStart { get; set; }
    /// <summary>Switch to this profile while a game runs (-1 = don't).</summary>
    public int GpuGameProfile { get; set; } = -1;

    // Motherboard fans (1.9)
    /// <summary>Master switch: off = every header is left to the board (BIOS / ASUS) as before.</summary>
    public bool BoardFanControl { get; set; }
    public List<BoardFanConfig> BoardFans { get; set; } = new();

    // Game library (1.9)
    /// <summary>Games the user added by hand (path to the .exe).</summary>
    public List<string> LibraryExtra { get; set; } = new();
    /// <summary>Games the user hid from the library (source:id).</summary>
    public List<string> LibraryHidden { get; set; } = new();
    public string LibrarySort { get; set; } = "recent";
    /// <summary>Pictures the user chose for a game (library key → file), instead of the store's.</summary>
    public Dictionary<string, string> GamePictures { get; set; } = new();

    // 2.0
    /// <summary>dark, light, or auto (follow Windows).</summary>
    public string Theme { get; set; } = "dark";
    /// <summary>The app's colours the user changed (part → #RRGGBB), for the dark and the light look each.</summary>
    public Dictionary<string, string> ThemeDark { get; set; } = new();
    public Dictionary<string, string> ThemeLight { get; set; } = new();
    /// <summary>Themes the user saved or got from someone.</summary>
    public List<UserTheme> MyThemes { get; set; } = new();
    /// <summary>Unsaved colours that a theme was put over, to go back to.</summary>
    public UserTheme? ThemeUndo { get; set; }
    /// <summary>1: has the colours of the new icon.</summary>
    public int Look { get; set; }
    /// <summary>The panel in liquid glass, and how clear it is (0–1; it never gets too clear to read).</summary>
    public bool Glass { get; set; } = true;
    public double GlassClear { get; set; } = 0.6;
    /// <summary>The glass takes the colours of the windows behind the panel, not only the wallpaper's.</summary>
    public bool GlassWindows { get; set; } = true;
    /// <summary>Back up a game's saves when it starts.</summary>
    public bool SaveAuto { get; set; } = true;
    /// <summary>Games whose saves aren't backed up automatically (library key).</summary>
    public List<string> SaveAutoOff { get; set; } = new();
    /// <summary>Save folders picked by hand (library key → folder).</summary>
    public Dictionary<string, string> SaveFolders { get; set; } = new();

    // 2.1: the in-game assistant (Gemini)
    /// <summary>The Gemini API key, encrypted for this Windows user (DPAPI). Empty = not set.</summary>
    public string AiKey { get; set; } = "";
    public string AiModel { get; set; } = GameAssistant.DefaultModel;
    /// <summary>Use whichever free model answers first, instead of <see cref="AiModel"/>.</summary>
    public bool AiAutoModel { get; set; } = true;
    /// <summary>hint / explain / full: how much the answer may give away.</summary>
    public string AiSpoiler { get; set; } = "explain";
    /// <summary>The hotkey asks the default question at once (no clicks needed mid-game).</summary>
    public bool AiAutoAsk { get; set; } = true;
    /// <summary>Circle what the answer points at over the game itself for a few seconds, not only in the chat.</summary>
    public bool AiMarkGame { get; set; } = true;
    /// <summary>Game → its Fandom wiki host, found once and remembered (or set by hand).</summary>
    public Dictionary<string, string> AiWikis { get; set; } = new();

    // 2.2
    /// <summary>Live wallpapers.</summary>
    public WallSettings Wall { get; set; } = new();

    // ---- Game mode (automatic while a game runs) ----
    public bool BoostEnabled { get; set; } = true;
    /// <summary>Give the game "High" CPU priority.</summary>
    public bool BoostPriority { get; set; } = true;
    /// <summary>Freeze known background downloaders/sync apps (OneDrive, torrents…) while they pull bandwidth.</summary>
    public bool BoostFreezeDownloaders { get; set; } = true;
    /// <summary>Apps (process names) to freeze for the whole game session, chosen by the user.</summary>
    public List<string> BoostFreezeApps { get; set; } = new();

    // ---- Alerts / privacy ----
    /// <summary>Master switch: no warning boxes or status messages in game (the HUD numbers stay).</summary>
    public bool AlertsOff { get; set; }
    /// <summary>The city of the prayer times and how they're worked out.</summary>
    public PrayerSettings? Prayer { get; set; }
    /// <summary>Keep the HUD out of screenshots, recordings and streams (only you see it).</summary>
    public bool HideFromCapture { get; set; } = true;

    // ---- Phone screen (LAN web page) ----
    public bool PhoneEnabled { get; set; }
    public int PhonePort { get; set; } = 8732;
    public string PhoneToken { get; set; } = NewToken();
    /// <summary>Also reachable from outside the home (secret https link through a Cloudflare quick tunnel).</summary>
    public bool PhoneRemote { get; set; }
    /// <summary>Allow pausing/resuming store downloads (and "shut down when done") from the phone, with PhonePin.</summary>
    public bool PhoneControl { get; set; } = true;
    /// <summary>6-digit code the phone asks for before it may change anything.</summary>
    public string PhonePin { get; set; } = NewPin();
    public static string NewPin() => System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
    public static string NewToken() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

    // ---- Play time / downloads ----
    /// <summary>When GameHUD started counting play time (first install, or the first session we know of).</summary>
    public DateTime? InstalledAt { get; set; }
    /// <summary>Tray message when a store download finishes.</summary>
    public bool DownloadDoneAlert { get; set; } = true;
    /// <summary>Shut the PC down once the store downloads have finished (turns itself off after it fires).</summary>
    public bool ShutdownWhenDone { get; set; }

    // ---- Updates ----
    public bool CheckUpdates { get; set; } = true;
    public string? SkipVersion { get; set; }

    // ---- Dual network (spread downloads over two internet lines) ----
    public bool DualNetEnabled { get; set; }
    public bool DualNetPauseInGame { get; set; } = true;
    /// <summary>The proxy settings Windows had before we switched them on, restored when the feature stops.</summary>
    public ProxyBackup? SavedProxy { get; set; }

    // ---- Weekly report / driver tracking ----
    public DateTime LastWeeklyReport { get; set; }
    public string? LastGpuDriver { get; set; }
    public DateTime GpuDriverChangedAt { get; set; }

    // ---- Stutter detector & session report ----
    public bool StutterAlerts { get; set; } = true;
    public bool ShowSessionReport { get; set; } = true;
    /// <summary>A few words over the game when it starts.</summary>
    public bool GreetGame { get; set; } = true;
    /// <summary>What was said the last times, so that it isn't said again soon.</summary>
    public List<string> GreetSaid { get; set; } = new();
    /// <summary>Exe paths of games seen recently (the system check looks at which drive they're on).</summary>
    public List<string> RecentGames { get; set; } = new();

    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameHUD");
    public static readonly string FilePath = Path.Combine(Dir, "settings.json");
    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return Migrate(JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), JsonOpts) ?? new Settings());
        }
        catch { }
        return Migrate(new Settings());
    }

    internal static Settings Migrate(Settings s)
    {
        if (!s.WidgetsInit)
        {
            // The one widget of 1.7 becomes the first entry of the list, where it was.
            var w = WidgetConfig.Create("Dashboard");
            w.Left = s.WidgetLeft; w.Top = s.WidgetTop;
            s.Widgets.Add(w);
            s.WidgetsInit = true;
        }
        s.Widgets.RemoveAll(w => w == null);
        if (Missing == null && Lang.All.All(l => l.Id != s.Language)) s.Language = Lang.Code; // what was found at this start stays
        if (s.GpuProfiles == null || s.GpuProfiles.Count != 3) s.GpuProfiles = GpuProfile.Defaults();
        foreach (var p in s.GpuProfiles)
            if (p.Curve == null || p.Curve.Count != GpuProfile.CurveTemps.Length) p.Curve = new() { 0, 0, 40, 55, 70, 85, 100 };
        s.BoardFans ??= new();
        s.BoardFans.RemoveAll(f => f == null || string.IsNullOrEmpty(f.Key));
        foreach (var f in s.BoardFans)
        {
            if (f.Curve == null || f.Curve.Count != GpuProfile.CurveTemps.Length) f.Curve = new() { 25, 30, 40, 55, 70, 85, 100 };
            f.Floor = Math.Clamp(f.Floor, 0, 100);
            f.Fixed = Math.Clamp(f.Fixed, f.Floor, 100);
        }
        s.LibraryExtra ??= new();
        s.LibraryHidden ??= new();
        s.GamePictures ??= new();
        s.SaveAutoOff ??= new();
        s.SaveFolders ??= new();
        s.AiWikis ??= new();
        s.AiKey ??= "";
        if (string.IsNullOrWhiteSpace(s.AiModel)) s.AiModel = GameAssistant.DefaultModel;
        if (s.AiSpoiler is not ("hint" or "explain" or "full")) s.AiSpoiler = "explain";
        if (s.Theme is not ("dark" or "light" or "auto")) s.Theme = "dark";
        s.ThemeDark = (s.ThemeDark ?? new()).Where(c => App.IsThemeColor(c.Key, c.Value)).ToDictionary(c => c.Key, c => c.Value);
        s.ThemeLight = (s.ThemeLight ?? new()).Where(c => App.IsThemeColor(c.Key, c.Value)).ToDictionary(c => c.Key, c => c.Value);
        s.MyThemes = (s.MyThemes ?? new()).Where(t => t != null).Select(t => t.Clean()).ToList();
        s.ThemeUndo = s.ThemeUndo?.Clean();
        if (s.Look < 1)
        {
            // Everyone gets the new colours once. Their own stay: in the list of themes, or one click away.
            s.MyThemes.ForEach(t => Themes.Fill(t));
            if (s.ThemeUndo != null) Themes.Fill(s.ThemeUndo);
            var had = new UserTheme { Dark = new(s.ThemeDark), Light = new(s.ThemeLight) };
            if (had.Dark.Count + had.Light.Count > 0 && !Themes.Ready.Concat(s.MyThemes).Any(t => t.SameColors(Themes.Fill(had)))) s.ThemeUndo = had;
            s.ThemeDark = new(); s.ThemeLight = new();
            s.Look = 1;
        }
        // Until 3.1 the times were only for Daraa: those who had it there keep it, the rest choose their city.
        s.Prayer ??= new() { City = !s.FirstRun && TimeZoneInfo.Local.Id == "Syria Standard Time" ? PrayerCity.Daraa() : null };
        s.Prayer.Clean();
        s.GlassClear = double.IsFinite(s.GlassClear) ? Math.Clamp(s.GlassClear, 0, 1) : 0.6;
        s.Wall = (s.Wall ?? new()).Clean();
        s.GpuSelected = Math.Clamp(s.GpuSelected, 0, 2);
        if (s.GpuActive > 2) s.GpuActive = -1;
        if (s.GpuGameProfile > 2) s.GpuGameProfile = -1;
        return s;
    }

    /// <summary>Screenshot runs: look, don't write.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public static bool NoSave;

    public void Save()
    {
        if (NoSave) return;
        try
        {
            Directory.CreateDirectory(Dir);
            // Write a temp file and swap it in, so a crash or power cut mid-save can't leave a broken settings file.
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }
}

public sealed class ProxyBackup
{
    public int ProxyEnable { get; set; }
    public string? ProxyServer { get; set; }
    public string? ProxyOverride { get; set; }
    public string? AutoConfigUrl { get; set; }
}

public sealed class HudColors
{
    public string Value { get; set; } = "#F2F4F8";
    public string Unit { get; set; } = "#8A93A3";
    public string Name { get; set; } = "#9AA3B2";
    public string Background { get; set; } = "#0E1014";
    public string Fps { get; set; } = "#FFB74D";
    public string Gpu { get; set; } = "#76E05A";
    public string Cpu { get; set; } = "#4FC3F7";
    public string Net { get; set; } = "#CE93D8";
    public string Vram { get; set; } = "#76E05A";
    public string Ram { get; set; } = "#4FC3F7";

    public HudColors Clone() => (HudColors)MemberwiseClone();

    public static readonly (string Name, HudColors Colors)[] Presets =
    {
        (Tr("كلاسيك"), new HudColors()),
        (Tr("نيون"), new HudColors { Value = "#FFFFFF", Unit = "#7DD3FC", Name = "#A5B4FC", Background = "#0B0620",
            Fps = "#F472B6", Gpu = "#22D3EE", Cpu = "#A78BFA", Net = "#34D399", Vram = "#22D3EE", Ram = "#A78BFA" }),
        (Tr("أحمر غيمنغ"), new HudColors { Value = "#FFFFFF", Unit = "#A1A1AA", Name = "#D4D4D8", Background = "#120A0A",
            Fps = "#FF4D4D", Gpu = "#FF4D4D", Cpu = "#FF8A4D", Net = "#FFC24D", Vram = "#FF4D4D", Ram = "#FF8A4D" }),
        (Tr("أبيض بسيط"), new HudColors { Value = "#FFFFFF", Unit = "#9CA3AF", Name = "#D1D5DB", Background = "#000000",
            Fps = "#FFFFFF", Gpu = "#FFFFFF", Cpu = "#FFFFFF", Net = "#FFFFFF", Vram = "#FFFFFF", Ram = "#FFFFFF" }),
        (Tr("ماتريكس"), new HudColors { Value = "#B6FFB0", Unit = "#3F8F3A", Name = "#6FCF68", Background = "#020A02",
            Fps = "#39FF14", Gpu = "#39FF14", Cpu = "#39FF14", Net = "#39FF14", Vram = "#39FF14", Ram = "#39FF14" }),
        (Tr("ذهبي"), new HudColors { Value = "#FFF7E0", Unit = "#B59A5B", Name = "#D9C08A", Background = "#100C04",
            Fps = "#FFC94D", Gpu = "#FFC94D", Cpu = "#FFE08A", Net = "#FFB020", Vram = "#FFC94D", Ram = "#FFE08A" }),
    };
}

/// <summary>Cached pid → process name / friendly description lookups.</summary>
public static class ProcessNames
{
    sealed record Entry(string Name, string Friendly, DateTime Seen);
    static readonly Dictionary<int, Entry> Cache = new();
    static readonly object Lock = new();

    static readonly Dictionary<string, string> KnownFriendly = new(StringComparer.OrdinalIgnoreCase)
    {
        ["svchost"] = Tr("خدمات ويندوز (تحديثات؟)"),
        ["System"] = Tr("ويندوز (System)"),
        ["steamwebhelper"] = "Steam",
        ["steam"] = "Steam",
        ["EpicGamesLauncher"] = "Epic Games",
        ["EpicWebHelper"] = "Epic Games",
        ["Battle.net"] = "Battle.net",
        ["msedgewebview2"] = Tr("WebView (تطبيق ويندوز)"),
        ["OneDrive"] = "OneDrive",
        ["MoUsoCoreWorker"] = "Windows Update",
        ["TiWorker"] = "Windows Update",
        ["XboxPcApp"] = "Xbox App",
        ["gamingservices"] = "Xbox Gaming Services",
    };

    /// <summary>Cheap: process name only (safe to call every second on the UI thread, even for anti-cheat-protected games).</summary>
    public static string Name(int pid)
    {
        lock (Lock)
        {
            if (Cache.TryGetValue(pid, out var e) && (DateTime.UtcNow - e.Seen).TotalMinutes < 5) return e.Name;
            if (Names.TryGetValue(pid, out var n) && (DateTime.UtcNow - n.Seen).TotalSeconds < 30) return n.Name;
        }
        if (pid == 4) return "System";
        if (pid == 0) return "Idle";
        string name;
        try { using var p = Process.GetProcessById(pid); name = p.ProcessName; }
        catch { return "pid " + pid; }
        lock (Lock)
        {
            if (Names.Count > 4000) Names.Clear();
            Names[pid] = (name, DateTime.UtcNow);
        }
        return name;
    }

    /// <summary>Name-only lookups, kept briefly (a pid can be reused by another program).</summary>
    static readonly Dictionary<int, (string Name, DateTime Seen)> Names = new();
    public static string Friendly(int pid) => Get(pid).Friendly;

    static Entry Get(int pid)
    {
        lock (Lock)
        {
            if (Cache.TryGetValue(pid, out var e) && (DateTime.UtcNow - e.Seen).TotalMinutes < 5) return e;
        }
        string name = pid == 4 ? "System" : pid == 0 ? "Idle" : "pid " + pid;
        string friendly = name;
        try
        {
            using var p = Process.GetProcessById(pid);
            name = p.ProcessName;
            friendly = name;
            if (KnownFriendly.TryGetValue(name, out var k)) friendly = k;
            else
            {
                try
                {
                    var desc = p.MainModule?.FileVersionInfo.FileDescription?.Trim();
                    if (!string.IsNullOrEmpty(desc) && desc.Length <= 32) friendly = desc;
                }
                catch { }
            }
        }
        catch { }
        var entry = new Entry(name, friendly, DateTime.UtcNow);
        lock (Lock)
        {
            if (Cache.Count > 4000) Cache.Clear();
            Cache[pid] = entry;
        }
        return entry;
    }
}
