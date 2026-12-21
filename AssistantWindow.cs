using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameHUD;

/// <summary>
/// The assistant's chat, as a panel on the side of the game's screen. It shows up without taking the focus from
/// the game; it only takes it when you click in the text box to type. Closing it hands the focus back to the game.
/// </summary>
public sealed class AssistantWindow : Window
{
    readonly Settings _s;
    readonly Action _save;
    readonly IntPtr _game;
    readonly string _gameName, _exeName;
    readonly List<AiTurn> _chat = new();
    readonly Action _openSettings;
    byte[]? _pendingImage;
    bool _black;
    CancellationTokenSource? _cts;

    readonly StackPanel _log = new();
    readonly ScrollViewer _scroll;
    readonly TextBox _input;
    readonly Button _send;
    readonly Image _thumb = new() { Stretch = Stretch.UniformToFill };
    readonly Border _thumbBox;
    readonly WrapPanel _quick = new() { Margin = new Thickness(0, 8, 0, 0) };
    bool _canFocus;

    static Brush R(string key) => (Brush)Application.Current.FindResource(key);

    public static readonly (string Label, string Question)[] Quick =
    {
        ("شو لازم اعمل هون؟", "شو لازم اعمل هلق هون؟"),
        ("نقطة ضعف البوس", "شو نقاط ضعف هالبوس وكيف بغلبه؟"),
        ("حل اللغز", "كيف بحل هاللغز؟"),
        ("وين روح؟", "وين لازم روح هلق؟"),
        ("شو هاد الغرض؟", "شو هاد الغرض/الشي اللي بالصورة وبشو بيفيدني؟"),
    };

    public AssistantWindow(Settings s, Action save, IntPtr game, string gameName, string exeName, byte[]? image, bool black, Action openSettings)
    {
        _s = s; _save = save; _game = game; _gameName = gameName; _exeName = exeName; _openSettings = openSettings;
        _pendingImage = image; _black = black;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        FlowDirection = FlowDirection.RightToLeft;
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        FontSize = 13.5;
        Foreground = R("Text");
        Title = "GameHUD مساعد";

        // Right edge of the game's screen.
        var scr = System.Windows.Forms.Screen.FromHandle(game == IntPtr.Zero ? new WindowInteropHelper(this).Handle : game).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow ?? this);
        double sx = dpi.DpiScaleX, sy = dpi.DpiScaleY;
        Width = 430;
        Height = Math.Min(scr.Height / sy - 40, 900);
        Left = scr.Right / sx - Width - 16;
        Top = scr.Top / sy + 20;

        // Header
        var title = new StackPanel();
        title.Children.Add(new TextBlock { Text = "🎮 مساعد اللعب", FontSize = 16, FontWeight = FontWeights.SemiBold });
        title.Children.Add(new TextBlock { Text = gameName, Foreground = R("Dim"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        var close = new Button { Content = "✕", Style = (Style)Application.Current.FindResource("Btn"), Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Top, ToolTip = "سكّر (Esc)" };
        close.Click += (_, _) => Close();
        var head = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(title);

        // How much to give away
        var spoil = new UniformGrid { Columns = 3, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (id, name) in new[] { ("hint", "تلميح"), ("explain", "شرح"), ("full", "الحل كامل") })
        {
            var level = id;
            var rb = new RadioButton { Style = (Style)Application.Current.FindResource("Seg"), GroupName = "aispoil", Content = name, IsChecked = _s.AiSpoiler == id, FlowDirection = FlowDirection.RightToLeft };
            rb.Checked += (_, _) => { _s.AiSpoiler = level; _save(); };
            spoil.Children.Add(new Border { Background = R("Card2"), CornerRadius = new CornerRadius(8), Margin = new Thickness(2), Child = rb });
        }

        // The screenshot
        var reshoot = new Button { Content = "📸 صورة جديدة", Style = (Style)Application.Current.FindResource("Btn"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, ToolTip = "بيخبّي اللوحة لحظة وبياخد صورة جديدة للعبة" };
        reshoot.Click += async (_, _) => await Reshoot();
        var tg = new Grid { Height = 120 };
        tg.Children.Add(_thumb);
        tg.Children.Add(reshoot);
        _thumbBox = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Margin = new Thickness(0, 10, 0, 0), Child = tg, Background = R("Card2") };
        ShowThumb();

        // Chat
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _log, Margin = new Thickness(0, 10, 0, 0) };

        // Quick questions + typing
        foreach (var (label, question) in Quick)
        {
            var q = question;
            var b = new Button { Content = label, Style = (Style)Application.Current.FindResource("Btn"), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => _ = Ask(q);
            _quick.Children.Add(b);
        }
        _input = new TextBox { MinHeight = 34, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, VerticalContentAlignment = VerticalAlignment.Center };
        _input.PreviewMouseDown += (_, _) => TakeFocus();
        _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = Ask(_input.Text); } };
        _send = new Button { Content = "اسأل", Style = (Style)Application.Current.FindResource("Primary"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
        _send.Click += (_, _) => _ = Ask(_input.Text);
        var typeRow = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        DockPanel.SetDock(_send, Dock.Right);
        typeRow.Children.Add(_send);
        typeRow.Children.Add(_input);

        var bottom = new StackPanel();
        bottom.Children.Add(_quick);
        bottom.Children.Add(typeRow);
        bottom.Children.Add(new TextBlock { Text = "Ctrl+Shift+A أو Esc بيسكّرها · الصورة ما بتنبعت إلا لما تسأل", Foreground = R("Dim"), FontSize = 11, Margin = new Thickness(0, 6, 0, 0) });

        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(spoil, Dock.Top);
        DockPanel.SetDock(_thumbBox, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(spoil);
        root.Children.Add(_thumbBox);
        root.Children.Add(bottom);
        root.Children.Add(_scroll);

        Content = new Border
        {
            Background = R("Bg"), BorderBrush = R("Stroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16), Child = root, Opacity = 0.97,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.5 },
        };

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Closed += (_, _) =>
        {
            _cts?.Cancel();
            _chat.Clear();
            _pendingImage = null;
            if (_game != IntPtr.Zero && _canFocus) SetForegroundWindow(_game); // back to the game
        };

        if (!GameAssistant.HasKey(_s)) NoKey();
        else if (_black) Note("⚠ الصورة طلعت سودا: اللعبة على Fullscreen حصري. خلّيها Borderless أو Windowed Fullscreen لحتى يشوفها المساعد. فيك تسأل بالكتابة عادي.", true);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Appears without stealing the focus from the game (a game that loses focus may minimise or pause).
        var h = new WindowInteropHelper(this).Handle;
        SetWindowLongPtr(h, -20, (IntPtr)((long)GetWindowLongPtr(h, -20) | 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */));
    }

    void TakeFocus()
    {
        if (_canFocus) return;
        _canFocus = true;
        var h = new WindowInteropHelper(this).Handle;
        SetWindowLongPtr(h, -20, (IntPtr)((long)GetWindowLongPtr(h, -20) & ~0x08000000L));
        Activate();
        _input.Focus();
    }

    public bool Busy => _cts != null;

    void ShowThumb()
    {
        if (_pendingImage == null) { _thumbBox.Visibility = Visibility.Collapsed; return; }
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.DecodePixelWidth = 420; // a small preview, not the full picture
        bmp.StreamSource = new MemoryStream(_pendingImage);
        bmp.EndInit();
        bmp.Freeze();
        _thumb.Source = bmp;
        _thumbBox.Visibility = Visibility.Visible;
    }

    async Task Reshoot()
    {
        Opacity = 0;
        await Task.Delay(120); // let the screen redraw without us
        var (img, black) = await Task.Run(() => (GameAssistant.Capture(_game, out bool b), b));
        Opacity = 1;
        if (img != null) { _pendingImage = img; _black = black; ShowThumb(); Note(black ? "⚠ الصورة الجديدة سودا (Fullscreen حصري)." : "📸 أخدت صورة جديدة، رح تروح مع سؤالك الجاي.", black); }
    }

    void NoKey()
    {
        var box = new StackPanel();
        box.Children.Add(new TextBlock { Text = "لازم مفتاح جيميناي (مجاني) أول مرة.", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        box.Children.Add(new TextBlock { Text = "بتعمله من aistudio.google.com بحسابك على Google وبتحطه بإعدادات GameHUD ← الألعاب ← المساعد.", Foreground = R("Dim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) });
        var open = new Button { Content = "افتح الإعدادات", Style = (Style)Application.Current.FindResource("Primary"), HorizontalAlignment = HorizontalAlignment.Left };
        open.Click += (_, _) => { _openSettings(); Close(); };
        box.Children.Add(open);
        _log.Children.Add(new Border { Background = R("Card"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8), Child = box });
    }

    void Note(string text, bool warn = false) =>
        _log.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = warn ? R("Warn") : R("Dim"), Margin = new Thickness(0, 0, 0, 8), FontSize = 12.5 });

    /// <summary>Asks a question (with the newest screenshot, if there's one waiting).</summary>
    public async Task Ask(string question)
    {
        question = question.Trim();
        if (question == "" || _cts != null) return;
        if (!GameAssistant.HasKey(_s)) { NoKey(); return; }
        _input.Text = "";

        var user = new AiTurn { User = true, Text = question, Image = _black ? null : _pendingImage };
        _pendingImage = null;
        _chat.Add(user);
        Bubble(question, true);

        var answerText = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
        var status = new TextBlock { Text = "عم يفكّر…", Foreground = R("Dim"), FontSize = 12 };
        var box = new StackPanel();
        box.Children.Add(status);
        box.Children.Add(answerText);
        _log.Children.Add(new Border { Background = R("Card"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(30, 0, 0, 10), Child = box });
        _scroll.ScrollToEnd();

        _cts = new CancellationTokenSource();
        _send.IsEnabled = false;
        foreach (Button b in _quick.Children) b.IsEnabled = false;
        var sb = new System.Text.StringBuilder();
        try
        {
            string answer = await Task.Run(() => GameAssistant.Ask(_s, _gameName, _exeName, _chat, _s.AiSpoiler,
                t => Dispatcher.BeginInvoke(() => { sb.Append(t); status.Visibility = Visibility.Collapsed; Render(answerText, sb.ToString()); _scroll.ScrollToEnd(); }),
                st => Dispatcher.BeginInvoke(() => { status.Text = st; status.Visibility = Visibility.Visible; }),
                _cts.Token));
            _chat.Add(new AiTurn { User = false, Text = answer });
            await Dispatcher.InvokeAsync(() => { status.Visibility = Visibility.Collapsed; Render(answerText, answer); });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _chat.Remove(user);
            status.Text = "✗ " + ex.Message;
            status.Foreground = R("Danger");
            status.TextWrapping = TextWrapping.Wrap;
            status.Visibility = Visibility.Visible;
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (IsLoaded)
            {
                _send.IsEnabled = true;
                foreach (Button b in _quick.Children) b.IsEnabled = true;
                _scroll.ScrollToEnd();
            }
        }
    }

    /// <summary>Screenshots only: a made-up exchange, no network.</summary>
    public void Demo()
    {
        if (Content is Border root) root.Effect = null; // the shadow's bounds throw the picture off
        _log.Children.Clear();
        Bubble("شو نقاط ضعف هالبوس وكيف بغلبه؟", true);
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
        Render(tb, "**Gladius** بيخاف من الـ **Holy**، وبيضرب نار.\n- لما يعوي بينقسم لـ 3 كلاب: ركّز عالأصلي اللي معه السيف.\n- ابعد عن الفيرس بولز، وادخل بعد السلسلة.\n- خود مقاومة نار قبل القتال.");
        _log.Children.Add(new Border { Background = R("Card"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(30, 0, 0, 10), Child = tb });
    }

    void Bubble(string text, bool user)
    {
        _log.Children.Add(new Border
        {
            Background = R("Accent"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 30, 10), HorizontalAlignment = HorizontalAlignment.Left, // RTL: shows on the right
            Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White },
        });
    }

    /// <summary>A little markdown: **bold**, "- " / "* " bullets, "#" headings.</summary>
    static void Render(TextBlock tb, string md)
    {
        tb.Inlines.Clear();
        var lines = md.Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            bool heading = false;
            var m = Regex.Match(line, @"^\s*#{1,4}\s+(.*)$");
            if (m.Success) { line = m.Groups[1].Value; heading = true; }
            var b = Regex.Match(line, @"^(\s*)[-*•]\s+(.*)$");
            if (b.Success) line = b.Groups[1].Value + "• " + b.Groups[2].Value;
            var parts = Regex.Split(line, @"(\*\*[^*]+\*\*)");
            foreach (var p in parts)
            {
                if (p == "") continue;
                bool bold = p.StartsWith("**") && p.EndsWith("**") && p.Length > 4;
                var run = new Run(bold ? p[2..^2] : p.Replace("**", ""));
                if (bold || heading) run.FontWeight = FontWeights.SemiBold;
                tb.Inlines.Add(run);
            }
            if (i < lines.Length - 1) tb.Inlines.Add(new LineBreak());
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
}
