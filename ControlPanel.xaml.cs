using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace GameHUD;

public interface IHudHost
{
    Settings Settings { get; }
    HwSnapshot Hw { get; }
    bool PawnIoInstalled { get; }
    NetSnapshot Net { get; }
    GameBoost Boost { get; }
    SessionTracker Sessions { get; }
    List<CheckResult> RunSystemCheck();
    void ShowReport(SessionStats s);
    SettingsLab Lab { get; }
    string LabToggle();
    DualNet Dual { get; }
    bool SetDualNet(bool on);
    PhoneServer Phone { get; }
    bool SetPhone(bool on);
    RemoteTunnel Tunnel { get; }
    void SetPhoneRemote(bool on);
    void NewPhoneLink();
    PlayLog Play { get; }
    Trend Trend { get; }
    string? PauseDownload(string store);
    void ResumeDownload(string store);
    string SetShutdownWhenDone(bool on);
    DownloadWatcher Downloads { get; }
    BatteryService Batteries { get; }
    GpuTuner Gpu { get; }
    /// <summary>Motherboard fan headers, as last read.</summary>
    IReadOnlyList<BoardFan> BoardFans { get; }
    string? BoardFanError { get; }
    /// <summary>Settings.BoardFans/BoardFanControl changed: hand the new plan to the fan driver.</summary>
    void BoardFansChanged();
    /// <summary>One board fan at 100% for 5 s, to tell which it is.</summary>
    void IdentifyFan(string key);
    StressTest Stress { get; }
    /// <summary>dark / light / auto: saves it, recolours the app and reopens the panel on the same page.</summary>
    void SetTheme(string theme);
    void SetLanguage(string id);
    void SetThemeColor(string key, string? hex, bool save);
    void ResetThemeColors();
    void TintFromAccent();
    /// <summary>All colours from a ready-made or saved theme.</summary>
    void UseTheme(UserTheme theme);
    string? RestoreNote { get; }
    Task BackupTo(string file);
    bool SameHardware(BackupInfo info);
    /// <summary>Restarts GameHUD with the backup's settings.</summary>
    void RestoreFrom(string file, bool sameHardware);
    void ReopenPanel(string? page = null);
    /// <summary>Opens a saved assistant chat (its folder) beside the panel.</summary>
    void OpenAssistantChat(string dir);
    void DeleteAssistantChat(string dir);
    /// <summary>Puts a saved profile on the graphics card; returns what happened, line by line.</summary>
    string ApplyGpu(int profile);
    /// <summary>The card back to its own settings.</summary>
    string ResetGpu();
    /// <summary>The live wallpapers.</summary>
    Wallpapers Walls { get; }
    ReleaseInfo? AvailableUpdate { get; }
    Task<ReleaseInfo?> CheckForUpdate();
    Task<string?> InstallUpdate(IProgress<double> progress);
    /// <summary>Saves settings and refreshes the HUD; rebuildLook = colors/layout/size changed.</summary>
    void SettingsChanged(bool rebuildLook);
    Task TryGreeting(Native.RECT monitor);
    /// <summary>Saves settings and redraws the desktop widgets.</summary>
    void WidgetsChanged();
    bool StartupEnabled();
    void SetStartup(bool on);
    void ExitApp();
}

public partial class ControlPanel : Window
{
    readonly DispatcherTimer _widgetTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly IHudHost _host;
    Settings S => _host.Settings;
    bool _loading;
    readonly DispatcherTimer _appsTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    bool _refreshing;
    List<AppUsage> _apps = new();
    readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, DateTime> _confirm = new(StringComparer.OrdinalIgnoreCase);
    DateTime _confirmAll;
    Action<string>? _colorTarget;

    static readonly string[] Swatches =
    {
        "#FFFFFF", "#E5E7EB", "#9CA3AF", "#6B7280", "#374151", "#000000",
        "#F43F5E", "#FF4D4D", "#FB923C", "#FFB74D", "#FACC15", "#FFE08A",
        "#A3E635", "#76E05A", "#34D399", "#39FF14", "#2DD4BF", "#22D3EE",
        "#4FC3F7", "#60A5FA", "#818CF8", "#8B5CF6", "#A78BFA", "#CE93D8",
        "#F472B6", "#E879F9", "#0E1014", "#0B0620", "#120A0A", "#0A1A12",
    };

    public ControlPanel(IHudHost host)
    {
        _host = host;
        _loading = true; // sliders fire ValueChanged while the XAML loads
        InitializeComponent();
        try
        {
            var logo = new BitmapImage(new Uri("pack://application:,,,/Assets/icon-256.png"));
            LogoImage.Source = logo;
            Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico"));
        }
        catch { }

        InitGlass(); // before the pages: they take their brushes as they're built
        BuildStaticParts();
        LoadValues();
        InitNav();
        NavHome.IsChecked = true;

        _appsTimer.Tick += (_, _) =>
        {
            RefreshApps();
            UpdateGameServerText();
            RefreshLab();
            if (PageNet.Visibility == Visibility.Visible) { UpdateDual(); BuildDownloads(); ShutdownSwitch.IsChecked = S.ShutdownWhenDone; }
            if (PageSessions.Visibility == Visibility.Visible) BuildPlay();
            if (PageHealth.Visibility == Visibility.Visible) BuildBatteries();
            if (PageAlerts.Visibility == Visibility.Visible) BuildPrayer();
            if (PagePhone.Visibility == Visibility.Visible) UpdatePhone();
        };
        _widgetTimer.Tick += (_, _) =>
        {
            if (PageWidgets.Visibility == Visibility.Visible) UpdateWidgetPreview();
            if (PageWall.Visibility == Visibility.Visible) UpdateWall(); else LivePlay();
            if (PageGpu.Visibility == Visibility.Visible) UpdateGpuLive();
            if (PageBoard.Visibility == Visibility.Visible) UpdateBoardLive();
            if (PageHome.Visibility == Visibility.Visible) UpdateHome();
            LogoImage.Source = App.LevelPicture(App.LevelOf(_host.Hw)) ?? LogoImage.Source;
        };
        _widgetTimer.Start();
        _appsTimer.Start();
        Loaded += (_, _) => RefreshApps();
        // Back from a game or a download: which one's running, and is there a new one?
        Activated += (_, _) => { if (PageHome.Visibility == Visibility.Visible && _games != null && (DateTime.UtcNow - _scannedAt).TotalSeconds > 20) ScanGames(); };
        Closed += (_, _) => { _appsTimer.Stop(); _widgetTimer.Stop(); LiveDrop(); };
        Loaded += (_, _) => _ = LoadGlass();
    }

    // ---------- Window chrome: dark title bar that blends with the window ----------

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        int round = 2;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, 4); // rounded corners
        PaintCaption();
        InitDrop();
    }

    /// <summary>The title bar in the window's own background colour, with a caption that reads on it.</summary>
    public void PaintCaption()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        var bg = CaptionColor();
        int on = App.Readable(bg) == Colors.White ? 1 : 0, caption = bg.R | bg.G << 8 | bg.B << 16; // BGR
        DwmSetWindowAttribute(h, 20, ref on, 4);       // immersive dark mode
        DwmSetWindowAttribute(h, 35, ref caption, 4);  // caption color
    }

    // ---------- Navigation ----------

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageApps == null) return;
        if (RebuildForTheme()) return;
        PageApps.Visibility = NavApps.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageLook.Visibility = NavLook.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageWall.Visibility = NavWall.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageWidgets.Visibility = NavWidgets.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageGpu.Visibility = NavGpu.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavGpu.IsChecked == true) BuildGpu();
        PageLibrary.Visibility = NavLibrary.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageBoard.Visibility = NavBoard.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavLibrary.IsChecked == true) BuildLibrary();
        PageHome.Visibility = NavHome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageSaves.Visibility = NavSaves.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageClean.Visibility = NavClean.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageLight.Visibility = NavLight.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageAssist.Visibility = NavAssist.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavAssist.IsChecked == true) BuildAssist();
        if (NavHome.IsChecked == true) BuildHome();
        if (NavSaves.IsChecked == true) BuildSaves();
        if (NavClean.IsChecked == true) { BuildClean(); UpdateShaderInfo(); }
        if (NavBoard.IsChecked == true) BuildBoard();
        if (NavWall.IsChecked == true) BuildWall();
        if (NavWidgets.IsChecked == true) BuildWidgets();
        PageAlerts.Visibility = NavAlerts.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageGeneral.Visibility = NavGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageBoost.Visibility = NavBoost.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageCheck.Visibility = NavCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageSessions.Visibility = NavSessions.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageLab.Visibility = NavLab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageHealth.Visibility = NavHealth.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageNet.Visibility = NavNet.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageTools.Visibility = NavTools.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PagePhone.Visibility = NavPhone.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavLab.IsChecked == true) { _labCount = -1; RefreshLab(); }
        if (NavHealth.IsChecked == true) { BuildBatteries(); BuildHealth(); }
        if (NavAlerts.IsChecked == true) BuildPrayer();
        if (NavNet.IsChecked == true) { BuildSpeed(); UpdateDual(); BuildDownloads(); }
        if (NavTools.IsChecked == true) BuildStartup();
        if (NavPhone.IsChecked == true) UpdatePhone();
        if (NavGeneral.IsChecked == true) RefreshUpdate();
        if (NavGeneral.IsChecked == true) BuildGamesList();
        if (NavApps.IsChecked == true || NavBoost.IsChecked == true) RefreshApps();
        if (NavBoost.IsChecked == true) { BuildFreezeList(); UpdateBoostStatus(); }
        if (NavCheck.IsChecked == true && !_checkedOnce) RunCheck();
        if (NavSessions.IsChecked == true) BuildSessions();
        SyncNav();
    }

    public void ShowPage(string page)
    {
        (page switch
        {
            "look" => NavLook, "wall" => NavWall, "widgets" => NavWidgets, "gpu" => NavGpu, "library" => NavLibrary, "board" => NavBoard,
            "home" => NavHome, "saves" => NavSaves, "clean" => NavClean, "light" => NavLight, "assist" => NavAssist, "alerts" => NavAlerts, "general" => NavGeneral,
            "boost" => NavBoost, "check" => NavCheck, "sessions" => NavSessions,
            "lab" => NavLab, "health" => NavHealth, "net" => NavNet, "tools" => NavTools, "phone" => NavPhone, "apps" => NavApps, _ => NavHome,
        }).IsChecked = true;
    }

    // ---------- Build ----------

    void BuildStaticParts()
    {
        var hw = _host.Hw;
        HwText.Text = $"{hw.GpuName}\n{hw.CpuName}";
        PawnIoCard.Visibility = _host.PawnIoInstalled ? Visibility.Collapsed : Visibility.Visible;

        foreach (var (label, val) in new[] { (Tr("فوق يمين"), "TopRight"), (Tr("فوق بالنص"), "TopCenter"), (Tr("فوق يسار"), "TopLeft"), (Tr("تحت يمين"), "BottomRight"), (Tr("تحت بالنص"), "BottomCenter"), (Tr("تحت يسار"), "BottomLeft") })
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Seg"), GroupName = "corner", Content = label, Tag = val, Margin = new Thickness(2), Padding = new Thickness(4, 6, 4, 6),
                FlowDirection = Dir,
            };
            rb.Checked += (_, _) => { if (_loading) return; S.Corner = val; _host.SettingsChanged(false); };
            CornerGrid.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }

        foreach (var (name, colors) in HudColors.Presets)
        {
            var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
            foreach (var hex in new[] { colors.Fps, colors.Gpu, colors.Cpu, colors.Net })
                dots.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = OverlayWindow.B(hex), Margin = new Thickness(1.5, 0, 1.5, 0) });
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new Border { Background = OverlayWindow.B(colors.Background), CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 5, 6, 5), Child = dots, Margin = new Thickness(0, 0, 8, 0) });
            content.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = (Style)FindResource("Btn"), Content = content, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8, 6, 12, 6) };
            b.Click += (_, _) => { S.Colors = colors.Clone(); _host.SettingsChanged(true); BuildColorGrid(); };
            PresetPanel.Children.Add(b);
        }

        foreach (var hex in Swatches)
        {
            var sw = new Button
            {
                Width = 30, Height = 30, Margin = new Thickness(4), Cursor = Cursors.Hand, ToolTip = hex,
                Template = SwatchTemplate(hex),
            };
            sw.Click += (_, _) => ApplyColor(hex);
            SwatchPanel.Children.Add(sw);
        }

        BuildSegs(FpsWarnPanel, "fpswarn", new[] { 0, 30, 45, 50, 60, 90, 120, 144 }, v => v == 0 ? Tr("مطفي") : v.ToString(),
            () => S.FpsWarn, v => { S.FpsWarn = v; _host.SettingsChanged(false); });
        BuildSegs(PingWarnPanel, "pingwarn", new[] { 100, 150, 200, 300 }, v => $"{v} ms",
            () => S.PingWarnMs, v => { S.PingWarnMs = v; _host.SettingsChanged(false); });

        foreach (var (label, host) in new[] { ("Cloudflare", "1.1.1.1"), ("Google", "8.8.8.8"), ("Quad9", "9.9.9.9") })
        {
            var b = new Button { Style = (Style)FindResource("Btn"), Content = $"{label} · {host}", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 5, 10, 5) };
            b.Click += (_, _) => { PingHostBox.Text = host; SaveHost(); };
            HostPresetPanel.Children.Add(b);
        }

        foreach (var (keys, desc) in new[]
        {
            ("Ctrl + Shift + O", Tr("تبديل: تلقائي / دايماً / مخفي")),
            ("Ctrl + Shift + D", Tr("تفاصيل أكتر")),
            ("Ctrl + Shift + L", Tr("تبديل الشكل: طولي / عرضي")),
            ("Ctrl + Shift + G", Tr("اعتبر التطبيق الحالي لعبة / لا تعتبره")),
            ("Ctrl + Shift + H", Tr("فتح هالنافذة")),
            ("Ctrl + Shift + B", Tr("مختبر الإعدادات: ابدأ تجربة A / B")),
            ("Ctrl + Shift + F9", Tr("الخلفية المتحركة: وقّفها / كمّل")),
            ("Ctrl + Shift + F10", Tr("الخلفية المتحركة: التالي")),
        })
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var chip = new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), Width = 150, Margin = new Thickness(0, 0, 12, 0) };
            chip.Child = new TextBlock { Text = keys, FlowDirection = FlowDirection.LeftToRight, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(chip);
            row.Children.Add(new TextBlock { Text = desc, VerticalAlignment = VerticalAlignment.Center });
            HotkeyList.Children.Add(row);
        }
    }

    void BuildSegs(Panel panel, string group, int[] values, Func<int, string> label, Func<int> get, Action<int> set)
    {
        foreach (var v in values)
        {
            var rb = new RadioButton { Style = (Style)FindResource("Seg"), GroupName = group, Content = label(v), Tag = v };
            rb.Checked += (_, _) => { if (!_loading) set(v); };
            panel.Children.Add(rb);
        }
    }

    static ControlTemplate SwatchTemplate(string hex)
    {
        var t = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.BackgroundProperty, OverlayWindow.B(hex));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        bd.SetValue(Border.BorderBrushProperty, OverlayWindow.B("#40FFFFFF"));
        bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        t.VisualTree = bd;
        return t;
    }

    void BuildColorGrid()
    {
        ColorGrid.Children.Clear();
        var c = S.Colors;
        var items = new (string Label, Func<string> Get, Action<string> Set)[]
        {
            (Tr("الأرقام"), () => c.Value, v => c.Value = v),
            (Tr("الوحدات (°C، %، W)"), () => c.Unit, v => c.Unit = v),
            (Tr("أسماء القطع"), () => c.Name, v => c.Name = v),
            (Tr("الخلفية"), () => c.Background, v => c.Background = v),
            ("FPS", () => c.Fps, v => c.Fps = v),
            ("GPU", () => c.Gpu, v => c.Gpu = v),
            ("CPU", () => c.Cpu, v => c.Cpu = v),
            ("NET", () => c.Net, v => c.Net = v),
            ("VRAM", () => c.Vram, v => c.Vram = v),
            ("RAM", () => c.Ram, v => c.Ram = v),
        };
        foreach (var it in items)
        {
            var sw = new Button { Width = 28, Height = 28, Cursor = Cursors.Hand, Template = SwatchTemplate(it.Get()), Margin = new Thickness(0, 0, 10, 0) };
            var hexText = new TextBlock { Text = it.Get().ToUpperInvariant(), Style = (Style)FindResource("DimText"), FlowDirection = FlowDirection.LeftToRight, VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel { Margin = new Thickness(0, 4, 24, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            row.Children.Add(sw);
            DockPanel.SetDock(hexText, Dock.Right);
            row.Children.Add(hexText);
            row.Children.Add(new TextBlock { Text = it.Label, VerticalAlignment = VerticalAlignment.Center });
            var set = it.Set;
            void Open()
            {
                _colorTarget = v => { set(v); _host.SettingsChanged(true); BuildColorGrid(); };
                HexBox.Text = it.Get().ToUpperInvariant();
                ColorPopup.PlacementTarget = sw;
                ColorPopup.IsOpen = true;
            }
            sw.Click += (_, _) => Open();
            row.MouseLeftButtonUp += (_, _) => Open();
            ColorGrid.Children.Add(row);
        }
    }

    void ApplyColor(string hex)
    {
        _colorTarget?.Invoke(hex);
        ColorPopup.IsOpen = false;
    }

    void HexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var hex = NormalizeHex(HexBox.Text);
        HexPreview.Background = hex == null ? Brushes.Transparent : OverlayWindow.B(hex);
    }

    void HexBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) HexApply_Click(sender, e); }

    void HexApply_Click(object sender, RoutedEventArgs e)
    {
        var hex = NormalizeHex(HexBox.Text);
        if (hex != null) ApplyColor(hex);
    }

    static string? NormalizeHex(string s)
    {
        s = s.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length != 7) return null;
        return int.TryParse(s[1..], System.Globalization.NumberStyles.HexNumber, null, out _) ? s.ToUpperInvariant() : null;
    }

    void LoadValues()
    {
        _loading = true;
        LayoutVertical.IsChecked = S.Layout != "Horizontal";
        LayoutHorizontal.IsChecked = S.Layout == "Horizontal";
        foreach (Border b in CornerGrid.Children)
            if (b.Child is RadioButton rb) rb.IsChecked = (string)rb.Tag == S.Corner;
        ScaleSlider.Value = S.Scale;
        OpacitySlider.Value = S.BackgroundOpacity;
        ScaleText.Text = $"{S.Scale * 100:0}%";
        OpacityText.Text = $"{S.BackgroundOpacity * 100:0}%";
        ShowFps.IsChecked = S.ShowFps;
        ShowGpu.IsChecked = S.ShowGpu;
        ShowCpu.IsChecked = S.ShowCpu;
        ShowNet.IsChecked = S.ShowNet;
        ShowDetails.IsChecked = S.Details;
        ShowBattery.IsChecked = S.ShowBattery;
        ShowWidget.IsChecked = S.ShowWidget;
        BatteryAlertSwitch.IsChecked = S.BatteryAlert;
        WelcomeLightSwitch.IsChecked = S.WelcomeLight;
        foreach (RadioButton rb in FpsWarnPanel.Children) rb.IsChecked = (int)rb.Tag == S.FpsWarn;
        foreach (RadioButton rb in PingWarnPanel.Children) rb.IsChecked = (int)rb.Tag == S.PingWarnMs;
        PingHostBox.Text = S.PingHost;
        PingModeAuto.IsChecked = S.PingMode != "Fixed";
        PingModeFixed.IsChecked = S.PingMode == "Fixed";
        UpdateGameServerText();
        ModeAuto.IsChecked = S.Mode == DisplayMode.Auto;
        ModeAlways.IsChecked = S.Mode == DisplayMode.Always;
        ModeOff.IsChecked = S.Mode == DisplayMode.Off;
        StartupSwitch.IsChecked = _host.StartupEnabled();
        BoostEnabledSwitch.IsChecked = S.BoostEnabled;
        BoostPrioritySwitch.IsChecked = S.BoostPriority;
        BoostDownloadsSwitch.IsChecked = S.BoostFreezeDownloaders;
        BoostPrioritySwitch.IsEnabled = BoostDownloadsSwitch.IsEnabled = S.BoostEnabled;
        StutterSwitch.IsChecked = S.StutterAlerts;
        ReportSwitch.IsChecked = S.ShowSessionReport;
        GreetSwitch.IsChecked = S.GreetGame;
        AlertsOffSwitch.IsChecked = S.AlertsOff;
        CaptureSwitch.IsChecked = S.HideFromCapture;
        UpdateSwitch.IsChecked = S.CheckUpdates;
        DualSwitch.IsChecked = S.DualNetEnabled;
        DualPauseSwitch.IsChecked = S.DualNetPauseInGame;
        PhoneSwitch.IsChecked = S.PhoneEnabled;
        RemoteSwitch.IsChecked = S.PhoneRemote;
        DlAlertSwitch.IsChecked = S.DownloadDoneAlert;
        PhoneCtlSwitch.IsChecked = S.PhoneControl;
        ShutdownSwitch.IsChecked = S.ShutdownWhenDone;
        BuildColorGrid();
        _loading = false;
    }

    /// <summary>Called by the app after a hotkey changed something.</summary>
    public void Reload() => LoadValues();

    // ---------- Look ----------

    void Layout_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.Layout = LayoutHorizontal.IsChecked == true ? "Horizontal" : "Vertical";
        _host.SettingsChanged(true);
    }

    void Scale_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ScaleText == null) return;
        ScaleText.Text = $"{e.NewValue * 100:0}%";
        if (_loading) return;
        S.Scale = Math.Round(e.NewValue, 2);
        _host.SettingsChanged(true);
    }

    void Opacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityText == null) return;
        OpacityText.Text = $"{e.NewValue * 100:0}%";
        if (_loading) return;
        S.BackgroundOpacity = Math.Round(e.NewValue, 2);
        _host.SettingsChanged(true);
    }

    void Show_Click(object sender, RoutedEventArgs e)
    {
        S.ShowFps = ShowFps.IsChecked == true;
        S.ShowGpu = ShowGpu.IsChecked == true;
        S.ShowCpu = ShowCpu.IsChecked == true;
        S.ShowNet = ShowNet.IsChecked == true;
        S.Details = ShowDetails.IsChecked == true;
        S.ShowBattery = ShowBattery.IsChecked == true;
        _host.SettingsChanged(false);
    }

    // ---------- Alerts ----------

    void PingMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.PingMode = PingModeFixed.IsChecked == true ? "Fixed" : "Auto";
        _host.SettingsChanged(false);
        UpdateGameServerText();
    }

    void UpdateGameServerText()
    {
        if (GameServerText == null) return;
        var n = _host.Net;
        string host = S.PingHost;
        if (S.PingMode == "Fixed")
            GameServerText.Text = Tf($"البينغ دايماً لـ {host}.");
        else if (n.GameServer == null)
            GameServerText.Text = Tf($"ما في لعبة شغّالة هلق، فالبينغ لـ {host}. أول ما تفوت عاللعبة بيلقط سيرفرها لحاله.");
        else if (n.GameUnreachable)
            GameServerText.Text = Tf($"🎮 سيرفر اللعبة: {n.GameServer} — ما بيرد عالبينغ ولا أي نقطة قبله، فعم نعرض بينغ {host} بداله.");
        else if (n.GameMeasuring)
            GameServerText.Text = Tf($"🎮 سيرفر اللعبة: {n.GameServer} — عم نقيس…");
        else
        {
            var v = n.Active(S);
            GameServerText.Text = Tf($"🎮 سيرفر اللعبة: {n.GameServer} — {(v.Ms is double ms ? $"{ms:0} ms" : Tr("ما في رد"))}")
                + (n.GameApprox ? Tr("  (≈ تقريبي: السيرفر ما بيرد عالبينغ، فعم نقيس لآخر نقطة قبله)") : "");
        }
    }

    void PingHost_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) SaveHost(); }
    void SaveHost_Click(object sender, RoutedEventArgs e) => SaveHost();

    void SaveHost()
    {
        var h = PingHostBox.Text.Trim();
        if (h.Length == 0 || h.Contains(' ')) return;
        S.PingHost = h;
        _host.SettingsChanged(false);
    }

    // ---------- General ----------

    void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.Mode = ModeAlways.IsChecked == true ? DisplayMode.Always : ModeOff.IsChecked == true ? DisplayMode.Off : DisplayMode.Auto;
        _host.SettingsChanged(false);
    }

    void Startup_Click(object sender, RoutedEventArgs e)
    {
        _host.SetStartup(StartupSwitch.IsChecked == true);
        StartupSwitch.IsChecked = _host.StartupEnabled();
    }

    void BuildGamesList()
    {
        GamesList.Children.Clear();
        var entries = S.AlwaysShow.Select(g => (g, true)).Concat(S.NeverShow.Select(g => (g, false))).ToList();
        if (entries.Count == 0)
        {
            GamesList.Children.Add(new TextBlock { Text = Tr("ما في شي مضاف يدوياً."), Style = (Style)FindResource("DimText") });
            return;
        }
        foreach (var (name, always) in entries)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var remove = new Button { Style = (Style)FindResource("DangerBtn"), Content = Tr("شيل"), Padding = new Thickness(10, 3, 10, 3) };
            remove.Click += (_, _) =>
            {
                if (always) S.AlwaysShow.Remove(name); else S.NeverShow.Remove(name);
                _host.SettingsChanged(false);
                BuildGamesList();
            };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var tag = new Border
            {
                Background = always ? OverlayWindow.B("#22" + Good[1..]) : OverlayWindow.B("#22" + Bad[1..]), CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock { Text = always ? Tr("يظهر دايماً") : Tr("ما يظهر أبداً"), FontSize = 11, Foreground = always ? OverlayWindow.B(Good) : OverlayWindow.B(Bad) },
            };
            row.Children.Add(tag);
            row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left });
            GamesList.Children.Add(row);
        }
    }

    void PawnIo_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://pawnio.eu") { UseShellExecute = true }); } catch { }
    }

    void Exit_Click(object sender, RoutedEventArgs e) => _host.ExitApp();

    // ---------- Settings lab ----------

    public void RefreshLab()
    {
        if (LabStatus == null) return;
        var lab = _host.Lab;
        (LabStatus.Text, LabButton.Content) = lab.State switch
        {
            SettingsLab.Phase.RecordingA => (Tf($"🧪 عم نسجّل تجربة A ({lab.Game}) — باقي {lab.Remaining:0} ثانية"), Tr("الغي")),
            SettingsLab.Phase.WaitingForB => (Tr("✅ خلصت A. غيّر إعداد واحد باللعبة وابدأ B."), Tr("ابدأ تجربة B")),
            SettingsLab.Phase.RecordingB => (Tf($"🧪 عم نسجّل تجربة B ({lab.Game}) — باقي {lab.Remaining:0} ثانية"), Tr("الغي")),
            _ => (Tr("جاهز. افتح اللعبة واضغط Ctrl+Shift+B، أو اضغط الزر وارجع للعبة."), Tr("ابدأ تجربة A")),
        };
        if (PageLab.Visibility == Visibility.Visible && _labCount != lab.History.Count) BuildLabList();
    }

    int _labCount = -1;

    void Lab_Click(object sender, RoutedEventArgs e)
    {
        LabStatus.Text = _host.LabToggle();
    }

    void BuildLabList()
    {
        var lab = _host.Lab;
        _labCount = lab.History.Count;
        LabList.Children.Clear();
        if (lab.History.Count == 0)
        {
            LabList.Children.Add(new TextBlock { Text = Tr("لسا ما عملت تجارب."), Style = (Style)FindResource("DimText") });
            return;
        }
        foreach (var r in lab.History.Take(40))
        {
            var res = r;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel();
            var label = new TextBox { Text = r.Label, FontWeight = FontWeights.SemiBold, ToolTip = Tr("شو غيّرت؟ اكتب هون (مثلاً: الظلال Ultra ← High)"), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 260 };
            label.LostFocus += (_, _) => lab.Rename(res, label.Text.Trim());
            label.KeyDown += (_, e) => { if (e.Key == Key.Enter) Keyboard.ClearFocus(); };
            left.Children.Add(label);
            left.Children.Add(new TextBlock { Text = $"{r.Game} · {r.At:yyyy/MM/dd HH:mm}", Style = (Style)FindResource("DimText"), Margin = new Thickness(2, 4, 0, 6) });
            left.Children.Add(new TextBlock
            {
                Text = Tf($"A: {r.A.AvgFps:0} FPS · 1% low {r.A.Low1:0} · تقطيع {r.A.Stutters}      B: {r.B.AvgFps:0} FPS · 1% low {r.B.Low1:0} · تقطيع {r.B.Stutters}"),
                Style = (Style)FindResource("DimText"), FlowDirection = Dir,
            });
            g.Children.Add(left);

            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var verdictColor = Math.Abs(r.FpsPct) < 3 ? App.Hex("Dim") : r.FpsDelta > 0 ? Good : Bad;
            right.Children.Add(new TextBlock { Text = r.Verdict, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = OverlayWindow.B(verdictColor), HorizontalAlignment = HorizontalAlignment.Right, FlowDirection = UiExt.DirectionOf(r.Verdict) });
            var del = new Button { Style = (Style)FindResource("DangerBtn"), Content = Tr("امسح"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
            del.Click += (_, _) => { lab.Delete(res); BuildLabList(); };
            right.Children.Add(del);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            LabList.Children.Add(CardOf(g));
        }
    }

    Border CardOf(UIElement child, Thickness? margin = null) => new()
    {
        Style = (Style)FindResource("CardBox"), Padding = new Thickness(14, 12, 14, 12), Margin = margin ?? new Thickness(0, 0, 0, 8), Child = child,
    };

    /// <summary>What a colour says, readable on the dark look and on the light one.</summary>
    static string Good => App.IsDark ? "#34D399" : "#0B7A55";
    static string Careful => App.Hex("Warn");
    static string Bad => App.Hex("Danger");
    static string Info => App.IsDark ? "#60A5FA" : "#1D62C4";

    TextBlock H2(string text) => new() { Text = text, Style = (Style)FindResource("H2") };
    TextBlock Dim(string text) => new() { Text = text, Style = (Style)FindResource("DimText") };

    // ---------- Weekly report (top of the Sessions page) ----------

    UIElement? WeeklyCard()
    {
        var w = Insights.LastWeek(_host.Sessions.History);
        if (w == null) return null;
        var sp = new StackPanel();
        sp.Children.Add(H2(Tr("آخر 7 أيام")));
        var tiles = new UniformGrid { Columns = 4 };
        double weekMinutes = _host.Play.Summarize().Buckets.First(b => b.Label == Tr("آخر 7 أيام")).Minutes; // same number as the play-time card
        tiles.Children.Add(Stat2(Tr("وقت اللعب"), Insights.Hours(weekMinutes),
            w.PrevMinutes > 0 ? (weekMinutes >= w.PrevMinutes ? Tf($"▲ أكتر من الأسبوع الماضي ({Insights.Hours(w.PrevMinutes)})") : Tf($"▼ أقل من الأسبوع الماضي ({Insights.Hours(w.PrevMinutes)})")) : Tf($"{w.Sessions} جلسات")));
        tiles.Children.Add(Stat2(Tr("أكتر لعبة"), w.TopGame ?? "—", Insights.Hours(w.TopGameMinutes)));
        tiles.Children.Add(Stat2(Tr("متوسط الفريمات"), w.AvgFps is double f ? $"{f:0} FPS" : "—", Tf($"تقطيع {w.Stutters} مرة")));
        tiles.Children.Add(Stat2(Tr("أعلى حرارة"), $"{w.MaxGpuTemp:0}° / {w.MaxCpuTemp:0}°", "GPU / CPU")); // both read left to right, so each label sits under its number
        sp.Children.Add(tiles);
        if (w.PingSpikes > 0) sp.Children.Add(Dim(Tf($"البينغ عِلي {w.PingSpikes} مرات هالأسبوع.")).WithMargin(0, 8, 0, 0));
        // It lies on a card already: glass on glass would only be murky.
        return new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 12), Child = sp };
    }

    // ---------- Play time (Sessions page) ----------

    void BuildPlay()
    {
        if (PlayBody == null) return;
        var p = _host.Play.Summarize();
        PlayBody.Children.Clear();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var since = Dim(Tf($"من {p.Since:yyyy/MM/dd}"));
        since.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(since, Dock.Right);
        head.Children.Add(since);
        head.Children.Add(H2(Tr("⏱ ساعات اللعب")).WithMargin(0, 0, 0, 0));
        PlayBody.Children.Add(head);
        var tiles = new UniformGrid { Columns = 4 };
        void Add(string label, double minutes, string? game)
        {
            var el = (FrameworkElement)Stat2(label, minutes < 1 ? "—" : Insights.Hours(minutes), game);
            el.Margin = new Thickness(0, 0, 12, 12);
            tiles.Children.Add(el);
        }
        Add(p.SessionLive ? Tr("🟢 الجلسة الحالية") : Tr("آخر جلسة"), p.SessionMinutes, p.SessionGame);
        foreach (var b in p.Buckets) Add(b.Label, b.Minutes, b.TopGame);
        PlayBody.Children.Add(tiles);
        PlayBody.Children.Add(Dim(Tr("بتنحسب كل دقيقة اللعبة فيها شغّالة، حتى الجلسات القصيرة. تحت كل رقم: أكتر لعبة لعبتها بهالفترة.")));
    }

    // ---------- Store downloads (Network page) ----------

    void BuildDownloads()
    {
        if (DlBody == null) return;
        // Rebuilt every second: don't swap the buttons out while one is being pressed, or the click gets lost.
        if (DlBody.IsMouseOver && Mouse.LeftButton == MouseButtonState.Pressed) return;
        DlBody.Children.Clear();
        var list = _host.Downloads.Current;
        if (list.Length == 0)
        {
            DlBody.Children.Add(Dim(Tr("ما في تحميل هلق. لما Steam أو Epic أو أي متجر تاني ينزّل لعبة أو تحديث، بيطلع هون قديش نزل والسرعة. وبستيم كمان النسبة والحجم والوقت الباقي.")));
            return;
        }
        foreach (var d in list)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var top = new DockPanel();
            var pct = new TextBlock { Text = d.Pct is double p ? $"{p:0}%" : "", FontWeight = FontWeights.SemiBold, FontSize = 15, Foreground = (Brush)FindResource("Accent"), FlowDirection = FlowDirection.LeftToRight };
            DockPanel.SetDock(pct, Dock.Right);
            top.Children.Add(pct);
            string title = d.Title ?? d.Store;
            top.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, FlowDirection = UiExt.DirectionOf(title), HorizontalAlignment = HorizontalAlignment.Left });
            sp.Children.Add(top);
            if (d.Pct is double pp)
                sp.Children.Add(new ProgressBar { Style = (Style)FindResource("Meter"), Maximum = 100, Value = pp, Height = 8, Margin = new Thickness(0, 6, 0, 4), FlowDirection = FlowDirection.LeftToRight, Foreground = (Brush)FindResource("Accent") });
            // Each piece gets its own direction, so Arabic and "18.3 GB / 43.5 GB" don't scramble each other.
            var parts = new List<string> { d.State, d.Store,
                d.Total is long t ? $"{DownloadWatcher.Size(d.Done)} / {DownloadWatcher.Size(t)}" : $"{DownloadWatcher.Size(d.Done)}" };
            if (d.Bps > 0) parts.Add(DownloadWatcher.Speed(d.Bps));
            if (d.Eta is TimeSpan e) parts.Add(Tr("باقي ") + DownloadWatcher.Eta(e));
            var meta = new WrapPanel();
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) meta.Children.Add(Dim(" · "));
                var tb = Dim(parts[i]);
                tb.FlowDirection = UiExt.DirectionOf(parts[i]);
                meta.Children.Add(tb);
            }
            sp.Children.Add(meta);
            var store = d.Store;
            var btn = new Button
            {
                Content = d.Paused ? Tr("▶ كمّل التحميل") : Tr("⏸ وقّف مؤقتاً"), Style = (Style)FindResource("Btn"),
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0),
                ToolTip = Tr("بيجمّد برنامج المتجر لحتى تكمّل (نافذته ما بتستجيب بهالوقت)"),
            };
            btn.Click += (_, _) =>
            {
                if (_host.Downloads.IsPaused(store)) _host.ResumeDownload(store);
                else if (_host.PauseDownload(store) is string err) MessageBox.Show(this, err, "Vitrio");
                BuildDownloads();
            };
            sp.Children.Add(btn);
            DlBody.Children.Add(sp);
        }
    }

    UIElement Stat2(string label, string value, string? sub)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        sp.Children.Add(Dim(label));
        // "24.6 Mbps" / "1813 ms" must read left to right, or the unit jumps in front of the number.
        // (Left = the start of the line, i.e. the right edge on this right-to-left page.)
        sp.Children.Add(new TextBlock { Text = value, FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0), FlowDirection = UiExt.DirectionOf(value), HorizontalAlignment = HorizontalAlignment.Left });
        if (sub != null) sp.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = (Brush)FindResource("Dim"), TextWrapping = TextWrapping.Wrap, FlowDirection = UiExt.DirectionOf(sub), HorizontalAlignment = HorizontalAlignment.Left });
        return sp;
    }

    // ---------- Prayer times (Alerts page) ----------

    void BuildPrayer()
    {
        if (PrayerGrid == null) return;
        PrayerGrid.Children.Clear();
        var times = PrayerTimes.For(PrayerTimes.NowDaraa.Date);
        var next = PrayerTimes.Next();
        for (int i = 0; i < times.Length; i++)
        {
            bool isNext = i == next.Index && times[i] == next.At;
            var sp = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            sp.Children.Add(new TextBlock { Text = PrayerTimes.Names[i], FontSize = 12, Foreground = isNext ? (Brush)FindResource("Accent") : (Brush)FindResource("Dim") });
            sp.Children.Add(new TextBlock { Text = times[i].ToString("h:mm"), FontSize = 17, FontWeight = isNext ? FontWeights.Bold : FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = NumSide, Foreground = isNext ? (Brush)FindResource("Accent") : (Brush)FindResource("Text") });
            PrayerGrid.Children.Add(sp);
        }
    }

    // ---------- Welcome lightning (Tools page) ----------

    void WelcomeLight_Click(object sender, RoutedEventArgs e)
    {
        S.WelcomeLight = WelcomeLightSwitch.IsChecked == true;
        _host.SettingsChanged(false);
    }

    async void WelcomeTest_Click(object sender, RoutedEventArgs e)
    {
        WelcomeTestButton.IsEnabled = false;
        WelcomeStatus.Text = Tr("⚡ تطلّع على الكيس…");
        WelcomeStatus.Text = await Task.Run(() => WelcomeLight.Play(false));
        WelcomeTestButton.IsEnabled = true;
    }

    // ---------- Device batteries (Health page) ----------

    void BatteryAlert_Click(object sender, RoutedEventArgs e)
    {
        S.BatteryAlert = BatteryAlertSwitch.IsChecked == true;
        _host.SettingsChanged(false);
    }

    void BuildBatteries()
    {
        if (BatteryBody == null) return;
        BatteryBody.Children.Clear();
        var list = _host.Batteries.Current;
        if (list.Length == 0)
        {
            BatteryBody.Children.Add(Dim(Tr("ما لقيت جهاز لاسلكي بيقول قديش بطاريته. بيشتغل مع: فارات Attack Shark (X11 وأخواتها)، يدّات Xbox، GameSir Nova 2، وأي جهاز بلوتوث ويندوز بيعرف بطاريته.")));
            return;
        }
        foreach (var b in list)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var top = new DockPanel();
            string color = b.Charging ? Good : b.Approx <= 15 ? Bad : b.Approx <= 30 ? Careful : Good;
            var pct = new TextBlock { Text = b.Text, FontWeight = FontWeights.SemiBold, FontSize = 15, Foreground = OverlayWindow.B(color), FlowDirection = UiExt.DirectionOf(b.Text) };
            DockPanel.SetDock(pct, Dock.Right);
            top.Children.Add(pct);
            string title = $"{b.Icon}  {b.Name}";
            top.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, FlowDirection = UiExt.DirectionOf(b.Name), HorizontalAlignment = HorizontalAlignment.Left });
            sp.Children.Add(top);
            sp.Children.Add(new ProgressBar { Style = (Style)FindResource("Meter"), Maximum = 100, Value = b.Approx, Height = 6, Margin = new Thickness(0, 6, 0, 3), FlowDirection = FlowDirection.LeftToRight, Foreground = OverlayWindow.B(color) });
            string kind = b.Kind switch { "mouse" => Tr("فارة"), "pad" => Tr("يد تحكم"), "keyboard" => Tr("كيبورد"), "headset" => Tr("سماعة"), _ => Tr("جهاز") };
            sp.Children.Add(Dim(kind + " · " + b.Source + (b.Asleep ? Tr(" · نايمة هلق (آخر قراءة)") : "") + (b.Pct == null && !b.Charging ? Tr(" · بتعطي مستوى تقريبي بس") : "")));
            BatteryBody.Children.Add(sp);
        }
    }

    // ---------- Health ----------

    bool _disksLoading;
    List<Insights.Disk>? _disks = Sample?.Disks;

    void BuildHealth()
    {
        HealthBody.Children.Clear();
        var history = _host.Sessions.History;
        HealthBody.Children.Add(TrendCard(Tr("حرارة الكرت وهو شغّال عالآخر"), Insights.TempTrend(history, s => s.GpuTempAtLoad), Insights.WeeklySeries(history, s => s.GpuTempAtLoad), 6, Tr("نظّف الغبار من الكيس والكرت، وتأكد إنه المراوح شغّالة.")));
        HealthBody.Children.Add(TrendCard(Tr("حرارة المعالج وقت اللعب"), Insights.TempTrend(history, s => s.CpuTempAvg), Insights.WeeklySeries(history, s => s.CpuTempAvg), 6, Tr("نظّف المبرّد، وإذا صار له أكتر من سنتين جدّد المعجون الحراري.")));

        // Disks
        var disks = new StackPanel();
        disks.Children.Add(H2(Tr("الهاردات")));
        if (_disks == null)
        {
            disks.Children.Add(Dim(Tr("عم نقرا صحة الهاردات…")));
            if (!_disksLoading)
            {
                _disksLoading = true;
                Task.Run(Insights.ReadDisks).ContinueWith(t => Dispatcher.Invoke(() =>
                {
                    _disks = t.IsCompletedSuccessfully ? t.Result : new();
                    _disksLoading = false;
                    if (PageHealth.Visibility == Visibility.Visible) BuildHealth();
                }));
            }
        }
        else if (_disks.Count == 0) disks.Children.Add(Dim(Tr("ما قدرنا نقرا معلومات الهاردات.")));
        else
            foreach (var d in _disks)
            {
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                string life = d.LifePct is double l ? Tf($"صحته {l:0}%") : Tr("الصحة غير معروفة");
                string color = d.LifePct is double l2 ? (l2 < 50 ? Bad : l2 < 80 ? Careful : Good) : App.Hex("Dim");
                var right = new TextBlock { Text = life, Foreground = OverlayWindow.B(color), FontWeight = FontWeights.SemiBold };
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);
                var info = new StackPanel();
                info.Children.Add(new TextBlock { Text = d.Name, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left });
                info.Children.Add(Dim(string.Join(" · ", new[] { d.TempC is double t ? $"{t:0}°C" : null, d.WrittenTB is double w ? Tf($"انكتب عليه {w:0.0} TB") : null }.Where(x => x != null))));
                row.Children.Add(info);
                disks.Children.Add(row);
            }
        HealthBody.Children.Add(CardOf(disks, new Thickness(0, 0, 0, 12)));

        // Upgrade advisor
        var adv = new StackPanel();
        adv.Children.Add(H2(Tr("مستشار الترقية")));
        var a = Insights.Upgrade(history);
        if (a == null)
            adv.Children.Add(Dim(Tr("محتاج تلعب شي 20 دقيقة على الأقل (من بعد هالتحديث) لحتى نعرف شو القطعة اللي حادّة أداءك.")));
        else
        {
            adv.Children.Add(new TextBlock { Text = a.Headline, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            adv.Children.Add(new TextBlock { Text = a.Detail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
            adv.Children.Add(Bar(Tr("الكرت كان الحد"), a.GpuPct, App.Hex("Accent")));
            adv.Children.Add(Bar(Tr("المعالج / اللعبة كان الحد"), a.CpuPct, App.Hex("Accent2")));
            adv.Children.Add(Bar(Tr("واصل لحد الشاشة"), a.CappedPct, Good));
            foreach (var x in a.Extras) adv.Children.Add(Dim("• " + x).WithMargin(0, 6, 0, 0));
            adv.Children.Add(Dim(Tf($"من {Insights.Hours(a.Minutes)} لعب بآخر شهرين.")).WithMargin(0, 8, 0, 0));
        }
        HealthBody.Children.Add(CardOf(adv, new Thickness(0, 0, 0, 12)));
    }

    UIElement TrendCard(string title, Insights.Trend t, List<double?> weeks, double warnDelta, string tip)
    {
        var sp = new StackPanel();
        sp.Children.Add(H2(title));
        if (t.Recent == null)
        {
            sp.Children.Add(Dim(Tr("لسا ما في جلسات كافية. كل ما تلعب أكتر، بتصير المقارنة أدق.")));
            return CardOf(sp, new Thickness(0, 0, 0, 12));
        }
        var head = new DockPanel();
        var chart = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, FlowDirection = FlowDirection.LeftToRight, Height = 44, Margin = new Thickness(14, 0, 0, 0) };
        double max = weeks.Where(w => w != null).Select(w => w!.Value).DefaultIfEmpty(1).Max();
        double min = weeks.Where(w => w != null).Select(w => w!.Value).DefaultIfEmpty(0).Min() - 5;
        foreach (var w in weeks)
            chart.Children.Add(new Border
            {
                Width = 12, Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Bottom,
                Height = w is double v ? Math.Max(4, (v - min) / Math.Max(1, max - min) * 44) : 4,
                Background = w == null ? (Brush)FindResource("Hover") : (Brush)FindResource("Accent"),
                ToolTip = w is double v2 ? $"{v2:0}°C" : Tr("ما في لعب هالأسبوع"),
            });
        DockPanel.SetDock(chart, Dock.Right);
        head.Children.Add(chart);
        var nums = new StackPanel();
        nums.Children.Add(new TextBlock { Text = $"{t.Recent:0}°C", FontSize = 26, FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = NumSide });
        nums.Children.Add(Dim(Tr("متوسط آخر أسبوعين")));
        head.Children.Add(nums);
        sp.Children.Add(head);
        if (t.Delta is double d)
        {
            string text = d >= warnDelta ? Tf($"⚠ صارت أسخن بـ{d:0} درجات من قبل. {tip}")
                        : d <= -3 ? Tf($"✅ صارت أبرد بـ{-d:0} درجات من قبل.")
                        : Tf($"✅ ثابتة تقريباً متل قبل ({(d >= 0 ? "+" : "")}{d:0}°).");
            sp.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Foreground = d >= warnDelta ? OverlayWindow.B(Careful) : (Brush)FindResource("Text") });
        }
        else sp.Children.Add(Dim(Tr("بعد كم أسبوع لعب بنقارنلك مع اللي قبل.")).WithMargin(0, 10, 0, 0));
        return CardOf(sp, new Thickness(0, 0, 0, 12));
    }

    UIElement Bar(string label, double pct, string color)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var bar = new ProgressBar { Style = (Style)FindResource("Meter"), Maximum = 100, Value = pct, Foreground = OverlayWindow.B(color), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(bar, 1); g.Children.Add(bar);
        var v = new TextBlock { Text = $"{pct:0}%", HorizontalAlignment = HorizontalAlignment.Right, FlowDirection = FlowDirection.LeftToRight };
        Grid.SetColumn(v, 2); g.Children.Add(v);
        return g;
    }

    // ---------- Network: speed test + dual network ----------

    bool _speedRunning;

    async void Speed_Click(object sender, RoutedEventArgs e)
    {
        if (_speedRunning) return;
        _speedRunning = true;
        SpeedButton.IsEnabled = false;
        try
        {
            var r = await SpeedTest.Run(new Progress<string>(m => SpeedStatus.Text = m), _host.Dual.Running && !_host.Dual.Paused);
            SpeedStatus.Text = Tr("خلص ✅") + (r.ViaDualNet ? Tr(" (من خلال دمج الخطين)") : "");
        }
        catch (Exception ex) { SpeedStatus.Text = Tr("ما زبط الفحص: ") + ex.Message; }
        finally { _speedRunning = false; SpeedButton.IsEnabled = true; BuildSpeed(); }
    }

    void BuildSpeed()
    {
        SpeedTiles.Children.Clear();
        SpeedHistory.Children.Clear();
        var last = SpeedTest.History.FirstOrDefault();
        if (last == null) return;
        SpeedTiles.Children.Add(Stat2(Tr("التنزيل"), $"{last.DownMbps:0.0} Mbps", $"≈ {last.DownMbps / 8:0.0} MB/s"));
        SpeedTiles.Children.Add(Stat2(Tr("الرفع"), $"{last.UpMbps:0.0} Mbps", $"≈ {last.UpMbps / 8:0.0} MB/s"));
        SpeedTiles.Children.Add(Stat2(Tr("البينغ"), $"{last.PingMs:0} ms", null));
        SpeedTiles.Children.Add(Stat2(Tr("التذبذب"), $"{last.JitterMs:0} ms", null));
        foreach (var r in SpeedTest.History.Skip(1).Take(5))
        {
            var line = Dim($"{r.At:MM/dd HH:mm} · ↓ {r.DownMbps:0.0} · ↑ {r.UpMbps:0.0} Mbps · {r.PingMs:0} ms{(r.ViaDualNet ? Tr(" · دمج") : "")}");
            line.FlowDirection = FlowDirection.LeftToRight;
            line.HorizontalAlignment = HorizontalAlignment.Left;
            SpeedHistory.Children.Add(line);
        }
    }

    void Dual_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, DualSwitch))
        {
            bool ok = _host.SetDualNet(DualSwitch.IsChecked == true);
            DualSwitch.IsChecked = _host.Settings.DualNetEnabled;
            if (!ok) _dualError = _host.Dual.Error;
        }
        else
        {
            S.DualNetPauseInGame = DualPauseSwitch.IsChecked == true;
            _host.SettingsChanged(false);
        }
        UpdateDual();
    }

    string? _dualError;

    void UpdateDual()
    {
        if (DualBox == null) return;
        DualBox.Children.Clear();
        var d = _host.Dual;
        var lines = d.Running ? d.Lines : DualNet.DetectLines();
        if (DualNet.VpnActive())
            DualBox.Children.Add(new TextBlock { Text = Tr("⚠ الـVPN شغّال: بيمرّق كل النت من خطه، فالدمج ما رح يفرق وهو شغّال."), Foreground = OverlayWindow.B(Careful), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        if (_dualError != null && !d.Running)
            DualBox.Children.Add(new TextBlock { Text = _dualError, Foreground = OverlayWindow.B(Bad), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        DualBox.Children.Add(new TextBlock
        {
            Text = d.Running ? (d.Paused ? Tr("⏸ واقف مؤقتاً وقت اللعب") : Tf($"✅ شغّال على {d.Lines.Count} خطوط")) : Tf($"الخطوط اللي لقيناها: {lines.Count}"),
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6),
        });
        foreach (var l in lines)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var speed = new TextBlock { Text = d.Running ? Tf($"{OverlayWindow.Rate(l.Bps).value}{OverlayWindow.Rate(l.Bps).unit} · {l.Active} اتصال") : "", FlowDirection = FlowDirection.LeftToRight, Foreground = (Brush)FindResource("Dim") };
            DockPanel.SetDock(speed, Dock.Right);
            row.Children.Add(speed);
            row.Children.Add(new TextBlock { Text = $"{(l.Wifi ? "📶" : "🔌")} {l.Name} — {l.Local}", FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left });
            DualBox.Children.Add(row);
        }
        if (d.Running)
        {
            List<string> who;
            lock (d.Clients) who = d.Clients.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{kv.Key} ×{kv.Value}").ToList();
            if (who.Count > 0) DualBox.Children.Add(Dim(Tr("مين عم يستفيد: ") + string.Join(Tr("، "), who)).WithMargin(0, 6, 0, 0));
        }
    }

    // ---------- Tools ----------

    void BuildStartup()
    {
        StartupList.Children.Clear();
        StartupList.Children.Add(Dim(Tr("عم نجمع…")));
        Task.Run(StartupApps.List).ContinueWith(t => Dispatcher.Invoke(() =>
        {
            StartupList.Children.Clear();
            var items = t.IsCompletedSuccessfully ? t.Result : new();
            if (items.Count == 0) { StartupList.Children.Add(Dim(Tr("ما في برامج."))); return; }
            var junk = items.Where(i => i.Broken).ToList();
            if (junk.Count > 0)
            {
                var box = new Border { Background = (Brush)FindResource("DangerSoft"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 10) };
                var d = new DockPanel();
                var clean = new Button { Style = (Style)FindResource("DangerBtn"), Content = Tf($"نظّف الزبالة ({junk.Count})"), VerticalAlignment = VerticalAlignment.Center };
                clean.Click += (_, _) =>
                {
                    var done = new List<string>();
                    foreach (var j in junk)
                        try { done.Add(StartupApps.Remove(j)); }
                        catch (Exception ex) { done.Add($"✗ «{j.Name}»: {ex.Message}"); }
                    BuildStartup();
                    MessageBox.Show(this, string.Join("\n", done), "Vitrio");
                };
                DockPanel.SetDock(clean, Dock.Right);
                d.Children.Add(clean);
                d.Children.Add(new TextBlock { Text = Tf($"🗑 {junk.Count} بتشتغل مع ويندوز وبرنامجها انمسح: ") + string.Join(Tr("، "), junk.Select(j => j.Name)), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                box.Child = d;
                StartupList.Children.Add(box);
            }
            foreach (var it in items)
            {
                var item = it;
                var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = it.Enabled, Margin = new Thickness(0, 4, 0, 4) };
                var label = new StackPanel();
                label.Children.Add(new TextBlock { Text = it.Name, FontWeight = FontWeights.SemiBold });
                var sub = Dim($"{it.Where}{(it.RamBytes > 0 ? Tf($" · شغّال هلق وآكل {Gb(it.RamBytes)}") : "")}");
                if (it.Broken) { sub.Text = it.Where + Tr(" · زبالة: برنامجه مو موجود"); sub.Foreground = (Brush)FindResource("Danger"); }
                label.Children.Add(sub);
                sw.Content = label;
                sw.ToolTip = it.Command;
                sw.Click += (_, _) =>
                {
                    try { StartupApps.SetEnabled(item, sw.IsChecked == true); }
                    catch (Exception ex) { sw.IsChecked = item.Enabled; MessageBox.Show(this, Tr("ما زبط: ") + ex.Message, "Vitrio"); }
                };
                StartupList.Children.Add(sw);
            }
        }));
    }

    void UpdateShaderInfo()
    {
        ShaderStatus.Text = Tr("عم نحسب الحجم…");
        Task.Run(ShaderCache.Size).ContinueWith(t => Dispatcher.Invoke(() =>
        {
            string size = Gb(t.IsCompletedSuccessfully ? t.Result : 0);
            var changed = S.GpuDriverChangedAt;
            ShaderStatus.Text = Tf($"حجم الكاش هلق: {size}") +
                (changed != default && (DateTime.Now - changed).TotalDays < 30 ? Tf($" · تعريف الكرت تحدّث قبل {(int)(DateTime.Now - changed).TotalDays} يوم، فهلق وقت مناسب للتنظيف.") : "");
        }));
    }

    async void Shader_Click(object sender, RoutedEventArgs e)
    {
        if (_host.Boost.Active) { ShaderStatus.Text = Tr("سكّر اللعبة أول، وبعدين نظّف."); return; }
        ShaderButton.IsEnabled = false;
        ShaderStatus.Text = Tr("عم ننظّف…");
        var (freed, skipped) = await Task.Run(ShaderCache.Clean);
        ShaderStatus.Text = Tf($"✅ نظّفنا {Gb(freed)}") + (skipped > 0 ? Tf($" ({skipped} ملف مستعمل هلق، تركناه)") : "");
        ShaderButton.IsEnabled = true;
    }

    // ---------- Phone ----------

    void Phone_Click(object sender, RoutedEventArgs e)
    {
        bool ok = _host.SetPhone(PhoneSwitch.IsChecked == true);
        PhoneSwitch.IsChecked = S.PhoneEnabled;
        PhoneError.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        PhoneError.Text = _host.Phone.Error ?? "";
        UpdatePhone();
    }

    string? _qrFor;

    void Remote_Click(object sender, RoutedEventArgs e)
    {
        _host.SetPhoneRemote(RemoteSwitch.IsChecked == true);
        UpdatePhone();
    }

    void NewLink_Click(object sender, RoutedEventArgs e)
    {
        _host.NewPhoneLink();
        _qrFor = null;
        UpdatePhone();
    }

    void PhoneCtl_Click(object sender, RoutedEventArgs e)
    {
        S.PhoneControl = PhoneCtlSwitch.IsChecked == true;
        _host.SettingsChanged(false);
    }

    void CopyUrl_Click(object sender, RoutedEventArgs e)
    {
        if (PhoneUrl.Text.StartsWith("http")) try { Clipboard.SetText(PhoneUrl.Text); } catch { }
    }

    void Shutdown_Click(object sender, RoutedEventArgs e)
    {
        _host.SetShutdownWhenDone(ShutdownSwitch.IsChecked == true);
    }

    void DlAlert_Click(object sender, RoutedEventArgs e)
    {
        S.DownloadDoneAlert = DlAlertSwitch.IsChecked == true;
        _host.SettingsChanged(false);
    }

    public void UpdatePhone()
    {
        if (PhoneOnPanel == null) return;
        var phone = _host.Phone;
        RemotePanel.Visibility = phone.Running ? Visibility.Visible : Visibility.Collapsed;
        PhoneCtlRow.Visibility = phone.Running ? Visibility.Visible : Visibility.Collapsed;
        PinText.Text = S.PhonePin;
        PhoneOnPanel.Visibility = phone.Running ? Visibility.Visible : Visibility.Collapsed;
        if (!phone.Running) return;
        var tunnel = _host.Tunnel;
        bool remote = S.PhoneRemote;
        RemoteStatus.Visibility = remote && tunnel.Status != "" ? Visibility.Visible : Visibility.Collapsed;
        RemoteStatus.Text = tunnel.Status;
        PhoneTips.Text = remote
            ? Tr("• هالرابط بيفتح من أي مكان: نت الموبايل أو أي واي فاي.\n• بيتغيّر كل ما يرجع البرنامج يشتغل (مثلاً بعد ما تطفي الجهاز)، فامسح الكود من جديد.\n• فيه رمز سري: لا تبعته لحدا. إذا وصل لحدا، اكبس «غيّر الرابط».")
            : Tr("• لازم الموبايل والكمبيوتر على نفس الشبكة.\n• إذا الـVPN شغّال، فعّل خيار «السماح بالشبكة المحلية» (Allow LAN) فيه، وإلا الموبايل ما رح يوصل.\n• الرابط فيه رمز خاص فيك، فما حدا غيرك على الشبكة بيعرفه.");
        var url = remote ? tunnel.Url : phone.Url;
        if (url == null)
        {
            PhoneUrl.Text = remote ? Tr("عم جهّز الرابط…") : Tr("ما لقيت عنوان الجهاز على الشبكة المحلية.");
            PhoneQr.Source = null;
            _qrFor = null;
            return;
        }
        PhoneUrl.Text = url;
        int viewers = phone.Viewers;
        PhoneViewers.Text = viewers > 0 ? Tf($"📱 في {viewers} جهاز فاتح الشاشة هلق") : Tr("ما في موبايل فاتحها هلق.");
        if (_qrFor != url)
        {
            _qrFor = url;
            using var gen = new QRCoder.QRCodeGenerator();
            using var data = gen.CreateQrCode(url, QRCoder.QRCodeGenerator.ECCLevel.M);
            var png = new QRCoder.PngByteQRCode(data).GetGraphic(8);
            var img = new BitmapImage();
            img.BeginInit();
            img.StreamSource = new System.IO.MemoryStream(png);
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.EndInit();
            img.Freeze();
            PhoneQr.Source = img;
        }
    }

    // ---------- Alerts / privacy / updates ----------

    void AlertsOff_Click(object sender, RoutedEventArgs e)
    {
        S.AlertsOff = AlertsOffSwitch.IsChecked == true;
        _host.SettingsChanged(false);
    }

    void Capture_Click(object sender, RoutedEventArgs e)
    {
        S.HideFromCapture = CaptureSwitch.IsChecked == true;
        _host.SettingsChanged(true);
    }

    void UpdateSwitch_Click(object sender, RoutedEventArgs e)
    {
        S.CheckUpdates = UpdateSwitch.IsChecked == true;
        _host.SettingsChanged(false);
    }

    public void RefreshUpdate()
    {
        if (UpdateText == null) return;
        var u = _host.AvailableUpdate;
        if (u == null)
        {
            UpdateText.Text = Tf($"عندك آخر نسخة ({Updater.Current.ToString(3)}).");
            UpdateButton.Content = Tr("افحص هلق");
            UpdateNews.Visibility = Visibility.Collapsed;
        }
        else
        {
            UpdateText.Text = Tf($"🎉 في نسخة جديدة {u.Tag} (عندك {Updater.Current.ToString(3)}). شوف شو الجديد فيها، وما بينزل شي لتكبس «نزّل وحدّث». الحجم {u.Size / 1048576.0:0} ميغا، وبعدها البرنامج بيرجع يفتح لحاله.");
            UpdateButton.Content = Tr("نزّل وحدّث");
            ShowNews(u);
        }
    }

    /// <summary>What the update brings, to be read before anything is downloaded.</summary>
    void ShowNews(ReleaseInfo u)
    {
        UpdateNews.Children.Clear();
        foreach (var (version, lines) in u.News)
        {
            UpdateNews.Children.Add(new TextBlock { Text = Tf($"شو الجديد بنسخة {version}"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) });
            foreach (var l in lines)
            {
                var t = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
                if (l.Title != "") t.Inlines.Add(new System.Windows.Documents.Run(l.Title) { FontWeight = FontWeights.SemiBold });
                t.Inlines.Add(new System.Windows.Documents.Run(l.Text) { Foreground = (Brush)FindResource("Dim") });
                var row = new DockPanel { Margin = new Thickness(4, 2, 0, 2), FlowDirection = UiExt.DirectionOf(l.Title + l.Text) };
                var dot = new TextBlock { Text = "•", Foreground = (Brush)FindResource("Accent"), Margin = new Thickness(0, 0, 8, 0), LineHeight = 20 };
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot); row.Children.Add(t);
                UpdateNews.Children.Add(row);
            }
        }
        UpdateNews.Visibility = u.News.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    async void Update_Click(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        try
        {
            if (_host.AvailableUpdate == null)
            {
                UpdateText.Text = Tr("عم نفحص…");
                await _host.CheckForUpdate();
                RefreshUpdate();
                return;
            }
            UpdateProgress.Visibility = Visibility.Visible;
            UpdateText.Text = Tr("عم ننزّل التحديث…");
            var err = await _host.InstallUpdate(new Progress<double>(p => UpdateProgress.Value = p));
            if (err != null) { UpdateText.Text = err; UpdateProgress.Visibility = Visibility.Collapsed; }
        }
        catch (Exception ex) { UpdateText.Text = Tr("ما زبط: ") + ex.Message; }
        finally { UpdateButton.IsEnabled = true; }
    }


    // ---------- Game mode ----------

    async void GreetTry_Click(object sender, RoutedEventArgs e)
    {
        GreetTry.IsEnabled = false;
        try { await _host.TryGreeting(Native.MonitorRect(Native.MonitorFromWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle, Native.MONITOR_DEFAULTTONEAREST))); await Task.Delay((int)(Greeting.Seconds * 1000)); }
        finally { GreetTry.IsEnabled = true; }
    }

    void BoostSwitch_Click(object sender, RoutedEventArgs e)
    {
        S.BoostEnabled = BoostEnabledSwitch.IsChecked == true;
        S.BoostPriority = BoostPrioritySwitch.IsChecked == true;
        S.BoostFreezeDownloaders = BoostDownloadsSwitch.IsChecked == true;
        S.StutterAlerts = StutterSwitch.IsChecked == true;
        S.ShowSessionReport = ReportSwitch.IsChecked == true;
        S.GreetGame = GreetSwitch.IsChecked == true;
        BoostPrioritySwitch.IsEnabled = BoostDownloadsSwitch.IsEnabled = S.BoostEnabled;
        _host.SettingsChanged(false);
        UpdateBoostStatus();
    }

    Border Chip(string text, string glyph, Brush bg, Action onClick, string? tooltip = null)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock
        {
            Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 10, Margin = new Thickness(8, 1, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8,
        });
        var chip = new Border
        {
            Background = bg, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6),
            Cursor = Cursors.Hand, Child = sp, ToolTip = tooltip,
        };
        if (bg == FindResource("Accent")) System.Windows.Documents.TextElement.SetForeground(chip, (Brush)FindResource("OnAccent"));
        chip.MouseLeftButtonUp += (_, _) => onClick();
        return chip;
    }

    void BuildFreezeList()
    {
        FreezeList.Children.Clear();
        if (S.BoostFreezeApps.Count == 0)
        {
            FreezeList.Children.Add(new TextBlock { Text = Tr("ما في برامج مختارة. اختار من تحت (مثلاً المتصفح)."), Style = (Style)FindResource("DimText") });
            return;
        }
        foreach (var name in S.BoostFreezeApps.ToList())
            FreezeList.Children.Add(Chip(name, "", (Brush)FindResource("Accent"), () =>
            {
                S.BoostFreezeApps.Remove(name);
                _host.SettingsChanged(false);
                BuildFreezeList();
                BuildFreezeCandidates();
            }, Tr("شيله من القائمة")));
    }

    void BuildFreezeCandidates()
    {
        FreezeCandidates.Children.Clear();
        var candidates = _apps
            .Where(a => a.HasWindow && !GameBoost.NeverFreeze.Contains(a.Key) && !S.BoostFreezeApps.Contains(a.Key, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(a => a.RamBytes).Take(14).ToList();
        if (candidates.Count == 0)
        {
            FreezeCandidates.Children.Add(new TextBlock { Text = _apps.Count == 0 ? Tr("عم نجمع البرامج…") : Tr("ما في برامج تانية مفتوحة."), Style = (Style)FindResource("DimText") });
            return;
        }
        foreach (var a in candidates)
            FreezeCandidates.Children.Add(Chip($"{a.Name}  ·  {Gb(a.RamBytes)}", "", (Brush)FindResource("Card2"), () =>
            {
                S.BoostFreezeApps.Add(a.Key);
                _host.SettingsChanged(false);
                BuildFreezeList();
                BuildFreezeCandidates();
            }, a.Key));
    }

    void UpdateBoostStatus()
    {
        if (BoostStatus == null) return;
        if (!S.BoostEnabled) { BoostStatus.Text = Tr("وضع اللعب مطفي."); return; }
        var b = _host.Boost;
        if (b.Active)
        {
            var frozen = b.FrozenNames.ToList();
            BoostStatus.Text = Tr("⚡ شغّال هلق مع اللعبة") + (frozen.Count > 0 ? Tr(" · مجمّد: ") + string.Join(Tr("، "), frozen) : "");
        }
        else BoostStatus.Text = Tr("⏳ جاهز — رح يشتغل لحاله أول ما تفتح لعبة.");
    }

    // ---------- System check ----------

    bool _checkedOnce;

    void RunCheck_Click(object sender, RoutedEventArgs e) => RunCheck();

    async void RunCheck()
    {
        _checkedOnce = true;
        RunCheckButton.IsEnabled = false;
        CheckSummary.Text = Tr("عم نفحص…");
        CheckList.Children.Clear();
        try
        {
            var results = await Task.Run(_host.RunSystemCheck);
            int ok = results.Count(r => r.Level == CheckLevel.Ok);
            int warn = results.Count(r => r.Level == CheckLevel.Warn);
            int info = results.Count(r => r.Level == CheckLevel.Info);
            CheckSummary.Text = warn == 0
                ? Tf($"✅ كلشي تمام — {ok} فحص ناجح") + (info > 0 ? Tf($" و{info} ملاحظات") : "")
                : (warn == 1 ? Tr("⚠️ شغلة وحدة محتاجة انتباه") : Tf($"⚠️ {warn} شغلات محتاجة انتباه")) + Tf($" · ✅ {ok} تمام") + (info > 0 ? Tf($" · ℹ️ {info} ملاحظات") : "");
            foreach (var r in results) CheckList.Children.Add(BuildCheckRow(r));
        }
        catch (Exception ex) { CheckSummary.Text = Tr("ما زبط الفحص: ") + ex.Message; }
        finally { RunCheckButton.IsEnabled = true; }
    }

    UIElement BuildCheckRow(CheckResult r)
    {
        var (glyph, color) = r.Level switch
        {
            CheckLevel.Warn => ("", Careful),
            CheckLevel.Info => ("", Info),
            _ => ("", Good),
        };
        var row = new DockPanel();
        var icon = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top,
            Background = OverlayWindow.B("#22" + color.TrimStart('#')),
            Child = new TextBlock
            {
                Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 14, Foreground = OverlayWindow.B(color),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);

        if (r.Fix != null && r.FixLabel != null)
        {
            var result = new TextBlock { Style = (Style)FindResource("DimText"), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 220, Margin = new Thickness(12, 0, 0, 0) };
            var fix = new Button { Style = (Style)FindResource("Primary"), Content = r.FixLabel, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var fixHost = new Grid();
            fixHost.Children.Add(fix);
            DockPanel.SetDock(fixHost, Dock.Right);
            row.Children.Add(fixHost);
            var apply = r.Fix;
            fix.Click += async (_, _) =>
            {
                fix.IsEnabled = false;
                string msg;
                try { msg = await Task.Run(apply); }
                catch (Exception ex) { msg = Tr("ما زبط: ") + ex.Message; }
                fixHost.Children.Clear();
                result.Text = msg;
                fixHost.Children.Add(result);
            };
        }

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = r.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = r.Detail, Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 3, 0, 0) });
        row.Children.Add(text);

        return new Border
        {
            Style = (Style)FindResource("CardBox"),
            BorderBrush = r.Level == CheckLevel.Warn ? OverlayWindow.B("#99" + Careful[1..]) : (Brush)FindResource("CardRim"), Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 8), Child = row,
        };
    }

    // ---------- Sessions ----------

    void BuildSessions()
    {
        BuildPlay();
        SessionList.Children.Clear();
        if (WeeklyCard() is { } week)
        {
            if (week is FrameworkElement fe) fe.Margin = new Thickness(10, 4, 10, 10);
            SessionList.Children.Add(week);
        }
        var list = _host.Sessions.History;
        if (list.Count == 0)
        {
            SessionList.Children.Add(new TextBlock
            {
                Text = Tr("لسا ما في جلسات. العب أي لعبة أكتر من دقيقتين وبتطلع هون."),
                Style = (Style)FindResource("DimText"), Margin = new Thickness(18, 12, 18, 12),
            });
            return;
        }
        foreach (var s in list.Take(60))
        {
            var g = new Grid { Margin = new Thickness(18, 8, 18, 8) };
            foreach (var w in new[] { -1.0, 90, 90, 80 })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            var name = new StackPanel();
            name.Children.Add(new TextBlock { Text = s.Game, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            name.Children.Add(new TextBlock { Text = Tf($"{s.Start:yyyy/MM/dd · HH:mm} · {s.Minutes:0} دقيقة"), Style = (Style)FindResource("DimText") });
            g.Children.Add(name);
            UIElement Stat(string v, string label, int col)
            {
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock { Text = v, FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = NumSide });
                sp.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("DimText"), FlowDirection = UiExt.DirectionOf(label), HorizontalAlignment = NumSide });
                Grid.SetColumn(sp, col);
                return sp;
            }
            g.Children.Add(Stat($"{s.AvgFps:0}", Tr("متوسط FPS"), 1));
            g.Children.Add(Stat($"{s.Low1:0}", "1% low", 2));
            g.Children.Add(Stat($"{s.Stutters}", Tr("تقطيع"), 3));
            var row = new Border { Child = g, Background = Brushes.Transparent, CornerRadius = new CornerRadius(8), Margin = new Thickness(6, 0, 6, 0), Cursor = Cursors.Hand };
            row.MouseEnter += (_, _) => row.Background = (Brush)FindResource("Card2");
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            var session = s;
            row.MouseLeftButtonUp += (_, _) => _host.ShowReport(session);
            SessionList.Children.Add(row);
        }
    }

    // ---------- Apps (RAM / VRAM) ----------

    void Sort_Checked(object sender, RoutedEventArgs e) { if (AppList != null) RenderApps(); }

    async void RefreshApps()
    {
        if (_refreshing || !IsVisible || (PageApps.Visibility != Visibility.Visible && PageBoost.Visibility != Visibility.Visible)) return;
        _refreshing = true;
        try
        {
            var apps = await Task.Run(ProcessMonitor.Snapshot);
            _apps = apps;
            if (PageApps.Visibility == Visibility.Visible) RenderApps();
            if (PageBoost.Visibility == Visibility.Visible) { BuildFreezeCandidates(); UpdateBoostStatus(); }
        }
        catch { }
        finally { _refreshing = false; }
    }

    void RenderApps()
    {
        var hw = _host.Hw;
        RamText.Text = $"{hw.RamUsedGB:0.0} / {hw.RamTotalGB:0} GB";
        RamBar.Value = hw.RamLoad;
        if (hw.VramUsedMB is float vu && hw.VramTotalMB is float vt && vt > 0)
        {
            VramText.Text = $"{vu / 1024:0.0} / {vt / 1024:0} GB";
            VramBar.Value = vu / vt * 100;
        }

        bool byVram = SortVram.IsChecked == true;
        var list = (byVram ? _apps.OrderByDescending(a => a.VramBytes).ThenByDescending(a => a.RamBytes) : _apps.OrderByDescending(a => a.RamBytes))
            .Take(25).ToList();
        long max = Math.Max(1, list.Count == 0 ? 1 : byVram ? list.Max(a => a.VramBytes) : list.Max(a => a.RamBytes));
        _selected.RemoveWhere(k => !_apps.Any(a => a.Key.Equals(k, StringComparison.OrdinalIgnoreCase)));

        AppList.Children.Clear();
        AppsLoading.Visibility = Visibility.Collapsed;
        foreach (var a in list) AppList.Children.Add(BuildAppRow(a, max, byVram));
        UpdateBoostButton();
    }

    UIElement BuildAppRow(AppUsage a, long max, bool byVram)
    {
        var g = new Grid { Margin = new Thickness(18, 0, 18, 0), MinHeight = 46 };
        foreach (var w in new[] { 30.0, -1, 90, 90, 86 })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });

        var tick = new CheckBox { Style = (Style)FindResource("Tick"), IsChecked = _selected.Contains(a.Key), VerticalAlignment = VerticalAlignment.Center };
        tick.Click += (_, _) =>
        {
            if (tick.IsChecked == true) _selected.Add(a.Key); else _selected.Remove(a.Key);
            UpdateBoostButton();
        };
        g.Children.Add(tick);

        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        nameRow.Children.Add(a.Icon != null
            ? new Image { Source = a.Icon, Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0) }
            : new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(5), Background = (Brush)FindResource("Card2"), Margin = new Thickness(0, 0, 10, 0) });
        var nameStack = new StackPanel();
        var title = new TextBlock { Text = a.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260 };
        if (a.Pids.Count > 1) title.Text += $"  ×{a.Pids.Count}";
        nameStack.Children.Add(title);
        double share = (double)(byVram ? a.VramBytes : a.RamBytes) / max;
        nameStack.Children.Add(new Border
        {
            Height = 3, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0),
            Width = Math.Max(4, 220 * share), Background = (Brush)FindResource(byVram ? "Accent" : "Accent2"), Opacity = 0.8,
        });
        nameRow.Children.Add(nameStack);
        Grid.SetColumn(nameRow, 1);
        g.Children.Add(nameRow);

        var ram = new TextBlock { Text = Gb(a.RamBytes), VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, FontWeight = byVram ? FontWeights.Normal : FontWeights.SemiBold };
        Grid.SetColumn(ram, 2); g.Children.Add(ram);
        var vram = new TextBlock { Text = a.VramBytes > 0 ? Gb(a.VramBytes) : "—", VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, FontWeight = byVram ? FontWeights.SemiBold : FontWeights.Normal, Foreground = a.VramBytes > 0 ? (Brush)FindResource("Text") : (Brush)FindResource("Dim") };
        Grid.SetColumn(vram, 3); g.Children.Add(vram);

        bool confirming = _confirm.TryGetValue(a.Key, out var until) && until > DateTime.UtcNow;
        var close = new Button
        {
            Style = (Style)FindResource("DangerBtn"), Content = confirming ? Tr("متأكد؟") : Tr("سكّر"), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(12, 4, 12, 4),
            ToolTip = Tr("بيسكّر كل نسخ البرنامج. إذا في شغل مش محفوظ رح يروح."),
        };
        if (confirming) { close.Background = (Brush)FindResource("Danger"); close.Foreground = (Brush)FindResource("OnDanger"); }
        close.Click += async (_, _) =>
        {
            if (!(_confirm.TryGetValue(a.Key, out var u) && u > DateTime.UtcNow))
            {
                _confirm[a.Key] = DateTime.UtcNow.AddSeconds(3);
                close.Content = Tr("متأكد؟");
                close.Background = (Brush)FindResource("Danger");
                close.Foreground = (Brush)FindResource("OnDanger");
                return;
            }
            _confirm.Remove(a.Key);
            close.IsEnabled = false;
            close.Content = Tr("عم يسكّر…");
            await ProcessMonitor.CloseAsync(a.Pids);
            _selected.Remove(a.Key);
            RefreshApps();
        };
        Grid.SetColumn(close, 4); g.Children.Add(close);

        var row = new Border { Child = g, Background = Brushes.Transparent, CornerRadius = new CornerRadius(8), Margin = new Thickness(6, 0, 6, 0) };
        row.MouseEnter += (_, _) => row.Background = (Brush)FindResource("Card2");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        return row;
    }

    void UpdateBoostButton()
    {
        var sel = _apps.Where(a => _selected.Contains(a.Key)).ToList();
        CloseSelectedButton.IsEnabled = sel.Count > 0;
        if (sel.Count == 0)
        {
            CloseSelectedText.Text = Tr("سكّر المحدد");
            BoostHint.Text = Tr("علّم البرامج اللي بدك تسكّرها وبعدين اضغط الزر.");
            return;
        }
        long ram = sel.Sum(a => a.RamBytes), vram = sel.Sum(a => a.VramBytes);
        BoostHint.Text = Tf($"رح توفّر تقريباً {Gb(ram)} رام") + (vram > 0 ? Tf($" و{Gb(vram)} VRAM") : "");
        CloseSelectedText.Text = _confirmAll > DateTime.UtcNow ? Tf($"متأكد؟ رح يتسكّر {sel.Count}") : Tf($"سكّر المحدد ({sel.Count})");
    }

    async void CloseSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_confirmAll <= DateTime.UtcNow)
        {
            _confirmAll = DateTime.UtcNow.AddSeconds(4);
            UpdateBoostButton();
            return;
        }
        _confirmAll = default;
        var pids = _apps.Where(a => _selected.Contains(a.Key)).SelectMany(a => a.Pids).ToList();
        CloseSelectedButton.IsEnabled = false;
        CloseSelectedText.Text = Tr("عم يسكّر…");
        await ProcessMonitor.CloseAsync(pids);
        _selected.Clear();
        RefreshApps();
    }

    static string Gb(long bytes) => bytes >= 1L << 30 ? $"{bytes / 1073741824.0:0.0} GB" : $"{bytes / 1048576.0:0} MB";
}

static class UiExt
{
    /// <summary>Text that starts with a Latin letter, digit or sign reads left-to-right (e.g. "1% low", "+18 FPS").</summary>
    /// <summary>
    /// The direction a piece of text reads in: decided by its first real letter ("1813 ms", "≈ 0.1 MB/s" → left to right;
    /// "12 جلسات", "باقي 5 دقيقة" → right to left). Numbers and symbols alone read left to right.
    /// </summary>
    /// <summary>For a text that may be in another language than the program: right to left if Arabic is a good part of it.</summary>
    public static FlowDirection SideOf(string text)
    {
        int arabic = text.Count(c => c is >= '\u0600' and <= '\u06FF' && char.IsLetter(c)), latin = text.Count(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z');
        return Lang.Rtl ? arabic == 0 && latin > 20 ? FlowDirection.LeftToRight : FlowDirection.RightToLeft : arabic * 3 > latin ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    }

    public static FlowDirection DirectionOf(string text)
    {
        foreach (char c in text)
        {
            if (c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF') return FlowDirection.RightToLeft;
            if (char.IsLetter(c)) return FlowDirection.LeftToRight;
        }
        return FlowDirection.LeftToRight;
    }

    public static T WithMargin<T>(this T el, double l, double t, double r, double b) where T : FrameworkElement
    {
        el.Margin = new Thickness(l, t, r, b);
        return el;
    }
}
