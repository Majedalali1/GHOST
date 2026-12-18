using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace GameHUD;

/// <summary>
/// A small card that lives on the desktop (behind every window, survives Win+D): the time and
/// Hijri date, the next prayer with a countdown, GPU/CPU temperature and load, RAM, device
/// batteries and a running store download. Drag it to move it; double-click opens the panel.
/// </summary>
public sealed class DesktopWidget : Window
{
    readonly Settings _s;
    readonly Action _openPanel;
    readonly TextBlock _time = T(34, FontWeights.Light), _date = T(12), _prayer = T(15, FontWeights.SemiBold), _prayerSub = T(11);
    readonly TextBlock _gpu = T(13), _cpu = T(13), _ram = T(13), _net = T(13), _extra = T(12);
    static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xB2));
    static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0xA7, 0x8B, 0xFA));
    static readonly Brush Hot = new SolidColorBrush(Color.FromRgb(0xF4, 0x3F, 0x5E));
    static readonly Brush Warm = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
    static readonly Brush Text = new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF2));
    static readonly CultureInfo Hijri = MakeHijri();

    public DesktopWidget(Settings s, Action openPanel)
    {
        _s = s;
        _openPanel = openPanel;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FlowDirection = FlowDirection.RightToLeft;
        FontFamily = new FontFamily("Segoe UI");
        Title = "GameHUD widget";

        _date.Foreground = Dim; _prayerSub.Foreground = Dim; _extra.Foreground = Dim;
        _prayer.Foreground = Accent;
        foreach (var t in new[] { _time, _gpu, _cpu, _ram, _net }) t.FlowDirection = FlowDirection.LeftToRight;
        _time.HorizontalAlignment = HorizontalAlignment.Right;

        var stats = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int row = 0;
        foreach (var (label, value) in new[] { ("كرت", _gpu), ("معالج", _cpu), ("رام", _ram), ("نت", _net) })
        {
            stats.RowDefinitions.Add(new RowDefinition());
            var l = T(12); l.Text = label; l.Foreground = Dim; l.Margin = new Thickness(0, 2, 0, 2);
            Grid.SetRow(l, row); stats.Children.Add(l);
            value.Margin = new Thickness(14, 2, 0, 2); value.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetRow(value, row); Grid.SetColumn(value, 1); stats.Children.Add(value);
            row++;
        }

        var body = new StackPanel { Width = 230 };
        body.Children.Add(_time);
        body.Children.Add(_date);
        body.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Margin = new Thickness(0, 10, 0, 10) });
        body.Children.Add(_prayer);
        body.Children.Add(_prayerSub);
        body.Children.Add(stats);
        body.Children.Add(_extra);
        _extra.Margin = new Thickness(0, 8, 0, 0);
        _extra.TextWrapping = TextWrapping.Wrap;

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(170, 15, 17, 21)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 14, 18, 14),
            Child = body,
        };

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { _openPanel(); return; }
            try { DragMove(); } catch { }
            _s.WidgetLeft = Left; _s.WidgetTop = Top; _s.Save();
        };
        Loaded += (_, _) => PlaceAtStart();
        SourceInitialized += (_, _) => PinToDesktop();
    }

    static TextBlock T(double size, FontWeight? weight = null) =>
        new() { FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = Text, TextTrimming = TextTrimming.CharacterEllipsis };

    static CultureInfo MakeHijri()
    {
        var c = (CultureInfo)CultureInfo.GetCultureInfo("ar-SA").Clone();
        c.DateTimeFormat.Calendar = new UmAlQuraCalendar();
        return c;
    }

    void PlaceAtStart()
    {
        var wa = SystemParameters.WorkArea;
        double left = _s.WidgetLeft ?? wa.Right - ActualWidth - 24, top = _s.WidgetTop ?? wa.Top + 24;
        // Keep it on a screen if the monitor setup changed.
        var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!vs.Contains(new Point(left + 20, top + 20))) { left = wa.Right - ActualWidth - 24; top = wa.Top + 24; }
        Left = left; Top = top;
    }

    /// <summary>Updates the card from the latest readings (called once a second).</summary>
    public void Update(HwSnapshot hw, NetSnapshot net, BatteryInfo[] batteries, DownloadInfo? download)
    {
        var now = DateTime.Now;
        _time.Text = now.ToString("h:mm");
        _date.Text = now.ToString("dddd d MMMM", CultureInfo.GetCultureInfo("ar-SY")) + " · " + now.ToString("d MMMM yyyy", Hijri) + " هـ";

        var (i, at) = PrayerTimes.Next();
        var left = at - PrayerTimes.NowDaraa;
        string wait = left.TotalHours >= 1 ? $"{(int)left.TotalHours}:{left.Minutes:00}" : $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} د";
        _prayer.Text = $"🕌 {PrayerTimes.Names[i]} بعد {wait}";
        _prayerSub.Text = $"الأذان {at:h:mm} بتوقيت درعا";

        _gpu.Text = Line(hw.GpuTemp, hw.GpuLoad);
        _gpu.Foreground = Heat(hw.GpuTemp, 75, 83);
        _cpu.Text = Line(hw.CpuTemp, hw.CpuLoad);
        _cpu.Foreground = Heat(hw.CpuTemp, 80, 90);
        _ram.Text = hw.RamTotalGB > 0 ? $"{hw.RamUsedGB:0.0} / {hw.RamTotalGB:0} GB" : "—";
        _ram.Foreground = hw.RamLoad >= 90 ? Hot : hw.RamLoad >= 80 ? Warm : Text;
        _net.Text = (net.PingMs is double p ? $"{p:0} ms" : "—") + $"  ↓ {Speed(net.DownBps)}";

        var extra = new List<string>();
        foreach (var b in batteries.Take(3)) extra.Add($"{b.Icon} {b.Name} {b.Text}");
        if (download != null)
            extra.Add($"⬇ {download.Title ?? download.Store}" + (download.Pct is double pct ? $" {pct:0}%" : ""));
        _extra.Text = string.Join("\n", extra);
        _extra.Visibility = extra.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    static string Line(float? temp, float? load) =>
        (temp is float t ? $"{t:0}°C" : "—") + "   " + (load is float l ? $"{l:0}%" : "—");

    static Brush Heat(float? t, float warm, float hot) => t >= hot ? Hot : t >= warm ? Warm : Text;

    static string Speed(double bps)
    {
        double kb = bps / 1024;
        return kb >= 1024 ? $"{kb / 1024:0.0} MB/s" : $"{kb:0} KB/s";
    }

    // ---- stay on the desktop ----

    void PinToDesktop()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        // Not in Alt+Tab, never takes focus.
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)((long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        // Owned by the desktop window, so "show desktop" (Win+D) leaves it in place.
        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero) SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, progman);
        HwndSource.FromHwnd(hwnd)?.AddHook(KeepAtBottom);
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>Whatever asks to bring it forward, it stays behind the other windows.</summary>
    static IntPtr KeepAtBottom(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & SWP_NOZORDER) == 0)
            {
                pos.hwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        else if (msg == WM_MOUSEACTIVATE) { handled = true; return (IntPtr)MA_NOACTIVATE; }
        return IntPtr.Zero;
    }

    const int GWL_EXSTYLE = -20, GWLP_HWNDPARENT = -8;
    const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const int WM_WINDOWPOSCHANGING = 0x0046, WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
    const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    static readonly IntPtr HWND_BOTTOM = new(1);

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }

    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? name);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
