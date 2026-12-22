using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace GameHUD;

/// <summary>"How did that session go?" — shown when a game closes, and from the Sessions page.</summary>
public sealed class SessionReportWindow : Window
{
    public SessionReportWindow(SessionStats s, SessionStats? previous, Settings settings)
    {
        Title = Tr("تقرير الجلسة — GameHUD");
        Width = 620;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FlowDirection = Dir;
        Background = Res<Brush>("Bg");
        Foreground = Res<Brush>("Text");
        FontFamily = Res<FontFamily>("UiFont");
        FontSize = 13;
        UseLayoutRounding = true;
        try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico")); } catch { }

        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };

        root.Children.Add(new TextBlock { Text = s.Game, FontSize = 22, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        root.Children.Add(new TextBlock
        {
            Text = $"{s.Start:yyyy/MM/dd · HH:mm} · {Duration(s.Minutes)}",
            Style = Res<Style>("DimText"), Margin = new Thickness(0, 2, 0, 16),
        });

        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-5, 0, -5, 0) };
        tiles.Children.Add(Tile(Tr("متوسط الفريمات"), $"{s.AvgFps:0}", "FPS", Delta(s.AvgFps, previous?.AvgFps, " FPS")));
        tiles.Children.Add(Tile("1% low", $"{s.Low1:0}", "FPS", Delta(s.Low1, previous?.Low1, "")));
        tiles.Children.Add(Tile(Tr("تقطيع"), $"{s.Stutters}", Tr("مرة"), null, s.Stutters >= 10 ? "#FFC857" : null));
        tiles.Children.Add(Tile(s.GamePing ? Tr("بينغ سيرفر اللعبة") : Tr("البينغ"), s.AvgPing is double ap ? $"{ap:0}" : "—", "ms", s.PingSpikes > 0 ? Tf($"عِلي {s.PingSpikes} مرة") : null));
        tiles.Children.Add(Tile(Tr("أعلى حرارة للكرت"), s.MaxGpuTemp > 0 ? $"{s.MaxGpuTemp:0}" : "—", "°C", null, s.MaxGpuTemp >= 85 ? "#FF5C5C" : s.MaxGpuTemp >= 78 ? "#FFC857" : null));
        tiles.Children.Add(Tile(Tr("أعلى حرارة للمعالج"), s.MaxCpuTemp > 0 ? $"{s.MaxCpuTemp:0}" : "—", "°C", null, s.MaxCpuTemp >= 92 ? "#FF5C5C" : s.MaxCpuTemp >= 85 ? "#FFC857" : null));
        tiles.Children.Add(Tile(Tr("شغل الكرت"), $"{s.AvgGpuLoad:0}", "%", null));
        tiles.Children.Add(Tile(Tr("شغل المعالج"), $"{s.AvgCpuLoad:0}", "%", null));
        root.Children.Add(tiles);

        // What it means
        var tips = Advice(s, settings);
        if (tips.Count > 0)
        {
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = Tr("شو يعني هاد"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            foreach (var t in tips)
                box.Children.Add(new TextBlock { Text = "• " + t, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
            root.Children.Add(Card(box));
        }

        if (s.StutterCauses.Count > 0)
        {
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = Tr("ليش صار التقطيع"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            foreach (var (cause, n) in s.StutterCauses.OrderByDescending(kv => kv.Value).Take(4))
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var count = new TextBlock { Text = $"×{n}", Foreground = Res<Brush>("Dim"), Margin = new Thickness(12, 0, 0, 0) };
                DockPanel.SetDock(count, Dock.Right);
                row.Children.Add(count);
                row.Children.Add(new TextBlock { Text = cause, TextWrapping = TextWrapping.Wrap, FlowDirection = UiExt.SideOf(cause) });
                box.Children.Add(row);
            }
            root.Children.Add(Card(box));
        }

        var ok = new Button { Style = Res<Style>("Primary"), Content = Tr("تمام"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(26, 8, 26, 8), Margin = new Thickness(0, 4, 0, 0), IsDefault = true, IsCancel = true };
        ok.Click += (_, _) => Close();
        root.Children.Add(ok);

        Content = root;
    }

    static List<string> Advice(SessionStats s, Settings settings)
    {
        var t = new List<string>();
        if (s.AvgGpuLoad >= 92)
            t.Add(Tr("الكرت كان شغّال عالآخر أغلب الوقت، يعني هو اللي حادد الفريمات. لفريمات أكتر: DLSS/FSR أو نزّل الظلال/الإضاءة."));
        else if (s.AvgGpuLoad < 75 && s.AvgFps < 200)
            t.Add(Tr("الكرت ما كان مضغوط، فالمعالج أو حد الفريمات باللعبة هو اللي حادد. ارفع إعدادات الجرافيكس بلا خوف، أو شيل حد الفريمات/V-Sync."));
        if (s.AvgFps > 0 && s.Low1 / s.AvgFps < 0.5)
            t.Add(Tr("الـ1% low أقل من نص المتوسط، يعني في تقطيع ملحوظ. شوف أسبابه تحت."));
        if (s.MaxGpuTemp >= 85) t.Add(Tr("حرارة الكرت عليت كتير. نظّف الغبار وتأكد إنه في هوا داخل للكيس."));
        if (s.MaxCpuTemp >= 92) t.Add(Tr("حرارة المعالج عليت كتير. تأكد من المبرّد والمعجون الحراري."));
        if (s.PingSpikes >= 3) t.Add(Tf($"البينغ عِلي {s.PingSpikes} مرات. تنبيهات GameHUD وقتها كانت بتقلّك السبب."));
        if (s.Stutters >= 5 && settings.GpuDriverChangedAt != default && (s.Start - settings.GpuDriverChangedAt).TotalDays is >= 0 and < 21)
            t.Add(Tr("تعريف الكرت تحدّث من فترة قريبة، والتقطيع ممكن يكون من كاش الشيدرات القديم. نظّفه من صفحة «أدوات»."));
        return t;
    }

    static string? Delta(double now, double? before, string unit)
    {
        if (before is not double b || b <= 0) return null;
        double d = now - b;
        if (Math.Abs(d) < 1) return Tr("متل المرة الماضية");
        return d > 0 ? Tf($"▲ {d:0}{unit} عن المرة الماضية") : Tf($"▼ {-d:0}{unit} عن المرة الماضية");
    }

    static string Duration(double minutes) => Insights.Hours(minutes); // no "and 0 minutes"

    static FrameworkElement Tile(string label, string value, string unit, string? sub, string? color = null)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = label, Style = Res<Style>("DimText"), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, FlowDirection = UiExt.DirectionOf(label), HorizontalAlignment = NumSide });
        var v = new TextBlock { FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = NumSide, Margin = new Thickness(0, 4, 0, 0) };
        v.Inlines.Add(new System.Windows.Documents.Run(value) { FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = color != null ? OverlayWindow.B(color) : Res<Brush>("Text") });
        v.Inlines.Add(new System.Windows.Documents.Run(" " + unit) { FontSize = 12, Foreground = Res<Brush>("Dim") });
        sp.Children.Add(v);
        if (sub != null)
            sp.Children.Add(new TextBlock
            {
                Text = sub, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                Foreground = sub.StartsWith("▲") ? OverlayWindow.B("#34D399") : sub.StartsWith("▼") ? OverlayWindow.B("#FF8FA3") : Res<Brush>("Dim"),
            });
        return new Border
        {
            Background = Res<Brush>("Card"), BorderBrush = Res<Brush>("Stroke"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(5), Child = sp,
        };
    }

    static Border Card(UIElement child) => new()
    {
        Background = Res<Brush>("Card"), BorderBrush = Res<Brush>("Stroke"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 12, 0, 0), Child = child,
    };

    static T Res<T>(string key) where T : class => (T)Application.Current.FindResource(key);

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        int on = 1, caption = 0x00151110;
        DwmSetWindowAttribute(h, 20, ref on, 4);
        DwmSetWindowAttribute(h, 35, ref caption, 4);
    }
}
