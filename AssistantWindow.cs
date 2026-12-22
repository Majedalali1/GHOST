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
    readonly AiChat _saved;
    readonly List<AiTurn> _chat; // the whole conversation about this game, also from earlier days
    readonly Action _openSettings;
    byte[]? _pendingImage;
    DateTime _shotAt = DateTime.Now;
    AiTurn? _live; // the question that went with the newest screenshot
    bool _black;
    int _shown;    // how many earlier lines are not on screen yet
    CancellationTokenSource? _cts;

    readonly StackPanel _log = new();
    readonly ScrollViewer _scroll;
    readonly TextBox _input;
    readonly Button _send;
    readonly Image _thumb = new() { Stretch = Stretch.UniformToFill };
    readonly Border _thumbBox;
    readonly WrapPanel _quick = new() { Margin = new Thickness(0, 8, 0, 0) };
    bool _canFocus;
    Window? _big;
    readonly List<Window> _rings = new();
    readonly (double X, double Y) _dpi;
    readonly Rect _screen; // the game's screen, in WPF units

    static Brush R(string key) => (Brush)Application.Current.FindResource(key);

    public static readonly (string Label, string Question)[] Quick =
    {
        (Tr("شو لازم اعمل هون؟"), Tr("شو لازم اعمل هلق هون؟")),
        (Tr("نقطة ضعف البوس"), Tr("شو نقاط ضعف هالبوس وكيف بغلبه؟")),
        (Tr("حل اللغز"), Tr("كيف بحل هاللغز؟")),
        (Tr("وين روح؟"), Tr("وين لازم روح هلق؟")),
        (Tr("شو هاد الغرض؟"), Tr("شو هاد الغرض/الشي اللي بالصورة وبشو بيفيدني؟")),
        (Tr("🔎 دوّر بالويكي"), Tr("دوّر بويكي اللعبة عن جواب سؤالي الأخير.")),
    };

    public AssistantWindow(Settings s, Action save, IntPtr game, string gameName, string exeName, AiChat chat, byte[]? image, bool black, Action openSettings)
    {
        _saved = chat; _chat = chat.Turns;
        _s = s; _save = save; _game = game; _gameName = gameName; _exeName = exeName; _openSettings = openSettings;
        _pendingImage = image; _black = black;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        FlowDirection = Dir;
        FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        FontSize = 13.5;
        Foreground = R("Text");
        Title = Tr("GameHUD مساعد");

        // Right edge of the game's screen.
        var scr = System.Windows.Forms.Screen.FromHandle(game == IntPtr.Zero ? new WindowInteropHelper(this).Handle : game).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow ?? this);
        double sx = dpi.DpiScaleX, sy = dpi.DpiScaleY;
        _dpi = (sx, sy);
        _screen = new Rect(scr.Left / sx, scr.Top / sy, scr.Width / sx, scr.Height / sy);
        Width = 430;
        Height = Math.Min(scr.Height / sy - 40, 900);
        Left = scr.Right / sx - Width - 16;
        Top = scr.Top / sy + 20;

        // Header
        var title = new StackPanel();
        title.Children.Add(new TextBlock { Text = Tr("🎮 مساعد اللعب"), FontSize = 16, FontWeight = FontWeights.SemiBold });
        title.Children.Add(new TextBlock { Text = gameName, Foreground = R("Dim"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        var close = new Button { Content = "✕", Style = (Style)Application.Current.FindResource("Btn"), Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Top, ToolTip = Tr("سكّر (Esc)") };
        close.Click += (_, _) => Close();
        var head = new DockPanel();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(title);

        // How much to give away
        var spoil = new UniformGrid { Columns = 3, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (id, name) in new[] { ("hint", Tr("تلميح")), ("explain", Tr("شرح")), ("full", Tr("الحل كامل")) })
        {
            var level = id;
            var rb = new RadioButton { Style = (Style)Application.Current.FindResource("Seg"), GroupName = "aispoil", Content = name, IsChecked = _s.AiSpoiler == id, FlowDirection = Dir };
            rb.Checked += (_, _) => { _s.AiSpoiler = level; _save(); };
            spoil.Children.Add(new Border { Background = R("Card2"), CornerRadius = new CornerRadius(8), Margin = new Thickness(2), Child = rb });
        }

        var model = ModelPicker(_s);
        model.Margin = new Thickness(2, 8, 2, 0);

        // The screenshot
        var reshoot = new Button { Content = Tr("📸 صورة جديدة"), Style = (Style)Application.Current.FindResource("Btn"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, ToolTip = Tr("بيخبّي اللوحة لحظة وبياخد صورة جديدة للعبة") };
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
        _input.TextChanged += (_, _) => { if (_cts != null) _send!.Content = _input.Text.Trim() == "" ? Tr("وقّف") : Tr("اسأل"); };
        _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = AskTyped(); } };
        _send = new Button { Content = Tr("اسأل"), Style = (Style)Application.Current.FindResource("Primary"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
        _send.Click += (_, _) => { if (_cts != null && _input.Text.Trim() == "") _cts.Cancel(); else _ = AskTyped(); };
        var typeRow = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        DockPanel.SetDock(_send, Dock.Right);
        typeRow.Children.Add(_send);
        typeRow.Children.Add(_input);

        var bottom = new StackPanel();
        bottom.Children.Add(_quick);
        bottom.Children.Add(typeRow);
        bottom.Children.Add(new TextBlock { Text = Tr("Ctrl+Shift+A أو Esc بيسكّرها · المحادثة بتضل محفوظة لهاللعبة"), Foreground = R("Dim"), FontSize = 11, Margin = new Thickness(0, 6, 0, 0) });

        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(spoil, Dock.Top);
        DockPanel.SetDock(model, Dock.Top);
        DockPanel.SetDock(_thumbBox, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(spoil);
        root.Children.Add(model);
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
            _big?.Close();
            ClearRings();
            _pendingImage = null;
            if (_game != IntPtr.Zero && _canFocus) SetForegroundWindow(_game); // back to the game
        };

        ShowHistory();
        if (!GameAssistant.HasKey(_s)) NoKey();
        else if (_black) Note(Tr("⚠ الصورة طلعت سودا: اللعبة على Fullscreen حصري. خلّيها Borderless أو Windowed Fullscreen لحتى يشوفها المساعد. فيك تسأل بالكتابة عادي."), true);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Appears without stealing the focus from the game (a game that loses focus may minimise or pause).
        NoActivate(this);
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

    /// <summary>
    /// "Model: … ▾": opens a list in place. Not a drop-down window, which would take the focus from the game.
    /// </summary>
    public static StackPanel ModelPicker(Settings s)
    {
        var btn = (Style)Application.Current.FindResource("Btn");
        var open = new Button { Style = btn, Padding = new Thickness(10, 5, 10, 5), HorizontalAlignment = HorizontalAlignment.Left };
        var list = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var note = new TextBlock { Text = Tr("تلقائي: إذا موديل تأخر بيشغّل غيره معه، وبيجاوبك الأسرع. إذا اخترت واحد بيلتزم فيه، إلا إذا كان مشغول أو خلص حده. موديلات Pro ممكن ما تكون بالمجاني."), Foreground = R("Dim"), FontSize = 11, TextWrapping = TextWrapping.Wrap };
        var drop = new StackPanel { Visibility = Visibility.Collapsed };
        drop.Children.Add(new ScrollViewer { MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        note.Margin = new Thickness(0, 4, 0, 0);
        drop.Children.Add(note);
        void Label() => open.Content = Tr("🧠 الموديل: ") + (s.AiAutoModel ? Tr("تلقائي (الأسرع)") : "\u2066" + s.AiModel.Replace("gemini-", "") + "\u2069") + " " + (drop.Visibility == Visibility.Visible ? "▴" : "▾");
        void Fill(IEnumerable<string?> models)
        {
            list.Children.Clear();
            foreach (var m in models.Append(s.AiModel).Distinct().Prepend(null))
            {
                var id = m;
                var b = new Button { Style = btn, Content = id?.Replace("gemini-", "") ?? Tr("تلقائي (الأسرع)"), FlowDirection = id == null ? Dir : FlowDirection.LeftToRight, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6) };
                if (id == (s.AiAutoModel ? null : s.AiModel)) { b.Background = R("Accent"); b.Foreground = R("OnAccent"); }
                b.Click += (_, _) => { GameAssistant.Pick(s, id); drop.Visibility = Visibility.Collapsed; Label(); };
                list.Children.Add(b);
            }
        }
        open.Click += async (_, _) =>
        {
            bool show = drop.Visibility != Visibility.Visible;
            drop.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            Label();
            if (!show) return;
            Fill(GameAssistant.KnownModels);
            Fill(await GameAssistant.Models(s));
        };
        Label();
        var panel = new StackPanel();
        panel.Children.Add(open);
        panel.Children.Add(drop);
        return panel;
    }

    public bool Busy => _cts != null;

    void ShowThumb()
    {
        if (_pendingImage == null) { _thumbBox.Visibility = Visibility.Collapsed; return; }
        _thumb.Source = Decode(_pendingImage, 420); // a small preview, not the full picture
        _thumbBox.Visibility = Visibility.Visible;
    }

    async Task Reshoot()
    {
        _big?.Close();
        ClearRings();
        Opacity = 0;
        await Task.Delay(120); // let the screen redraw without us
        var (img, black) = await Task.Run(() => (GameAssistant.Capture(_game, out bool b), b));
        Opacity = 1;
        if (img != null) { _pendingImage = img; _shotAt = DateTime.Now; _black = black; ShowThumb(); Note(black ? Tr("⚠ الصورة الجديدة سودا (Fullscreen حصري).") : Tr("📸 أخدت صورة جديدة، رح تروح مع سؤالك الجاي."), black); }
    }

    void NoKey()
    {
        var box = new StackPanel();
        box.Children.Add(new TextBlock { Text = Tr("لازم مفتاح جيميناي (مجاني) أول مرة."), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        box.Children.Add(new TextBlock { Text = Tr("بتعمله من aistudio.google.com بحسابك على Google وبتحطه بإعدادات GameHUD ← الألعاب ← المساعد."), Foreground = R("Dim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) });
        var open = new Button { Content = Tr("افتح الإعدادات"), Style = (Style)Application.Current.FindResource("Primary"), HorizontalAlignment = HorizontalAlignment.Left };
        open.Click += (_, _) => { _openSettings(); Close(); };
        box.Children.Add(open);
        _log.Children.Add(new Border { Background = R("Card"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8), Child = box });
    }

    void Note(string text, bool warn = false) =>
        _log.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = warn ? R("Warn") : R("Dim"), Margin = new Thickness(0, 0, 0, 8), FontSize = 12.5 });

    /// <summary>Sends what's typed. While an answer is being written it replaces that question, like interrupting someone.</summary>
    async Task AskTyped()
    {
        string typed = _input.Text.Trim();
        if (typed == "") return;
        if (_cts != null)
        {
            _cts.Cancel();
            while (_cts != null) await Task.Delay(30);
            if (!IsLoaded || _input.Text.Trim() != typed) return; // already sent by a second press
        }
        await Ask(typed);
    }

    /// <summary>Asks a question (with the newest screenshot, if there's one waiting).</summary>
    public async Task Ask(string question)
    {
        question = question.Trim();
        if (question == "" || _cts != null) return;
        if (!GameAssistant.HasKey(_s)) { NoKey(); return; }
        _input.Text = "";

        var user = new AiTurn { User = true, Text = question, Image = _black ? null : _pendingImage };
        if (user.Image != null) _live = user;
        _pendingImage = null;
        ClearRings();
        _chat.Add(user);
        _log.Children.Add(Bubble(question));

        var answerText = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
        var status = new TextBlock { Text = Tr("عم يفكّر…"), Foreground = R("Dim"), FontSize = 12 };
        var box = AnswerBox(answerText);
        box.Children.Insert(0, status);
        _scroll.ScrollToEnd();

        _cts = new CancellationTokenSource();
        _send.Content = Tr("وقّف");
        foreach (Button b in _quick.Children) b.IsEnabled = false;
        var sb = new System.Text.StringBuilder();
        var about = _chat.LastOrDefault(t => t.HasImage); // the picture the answer talks about
        var asked = new List<AiTurn>(_chat);
        try
        {
            string answer = await Task.Run(() => GameAssistant.Ask(_s, _gameName, _exeName, asked, _s.AiSpoiler,
                t => Dispatcher.BeginInvoke(() => { if (t == GameAssistant.StartOver) { sb.Clear(); answerText.Text = ""; return; } sb.Append(t); status.Visibility = Visibility.Collapsed; Render(answerText, GameAssistant.SplitMarks(sb.ToString()).Text); _scroll.ScrollToEnd(); }),
                st => Dispatcher.BeginInvoke(() => { status.Text = st; status.Visibility = Visibility.Visible; }),
                _cts.Token));
            var (text, marks) = GameAssistant.SplitMarks(answer);
            if (text == "" && marks.Count > 0) text = Tr("هون 👇");
            _chat.Add(new AiTurn { User = false, Text = text, Model = GameAssistant.ModelInUse, Marks = marks.Count > 0 ? marks : null });
            var turns = new List<AiTurn>(_chat);
            var (picture, failed) = await Task.Run(() => (marks.Count > 0 ? about?.Picture() : null, AiChats.Save(_saved, turns)));
            if (failed != null) Note(Tr("⚠ ما قدرت احفظ المحادثة: ") + failed, true);
            await Dispatcher.InvokeAsync(() =>
            {
                Render(answerText, text);
                if (picture != null && IsLoaded)
                {
                    box.Children.Add(Pointed(picture, marks));
                    // Over the game only while it's likely still showing the same thing.
                    if (_s.AiMarkGame && about == _live && DateTime.Now - _shotAt < TimeSpan.FromSeconds(60)) ShowOnGame(marks);
                }
                string used = "\u2066" + GameAssistant.ModelInUse?.Replace("gemini-", "") + "\u2069";
                bool other = !_s.AiAutoModel && GameAssistant.ModelInUse != _s.AiModel;
                status.Text = other ? Tf($"جاوب {used} لأن اللي اخترته مشغول") : used;
                status.Visibility = Visibility.Visible;
            });
        }
        catch (OperationCanceledException) when (_cts?.IsCancellationRequested == true)
        {
            _chat.Remove(user);
            answerText.Text = "";
            if (IsLoaded) _pendingImage ??= user.Image;
            status.Text = Tr("وقّفته.");
            status.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            _chat.Remove(user);
            if (IsLoaded) _pendingImage ??= user.Image; // so asking again still sends the picture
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
                _send.Content = Tr("اسأل");
                foreach (Button b in _quick.Children) b.IsEnabled = true;
                _scroll.ScrollToEnd();
            }
        }
    }

    // ---------- pointing at things in the screenshot ----------

    /// <summary>The screenshot with what the answer talks about circled; a click opens it large.</summary>
    FrameworkElement Pointed(byte[] picture, List<AiMark> marks)
    {
        var img = Marked(picture, marks, 344, 600);
        img.Cursor = Cursors.Hand;
        img.ToolTip = Tr("اكبس لتكبّرها");
        img.MouseLeftButtonUp += (_, _) => ShowBig(picture, marks);
        var stack = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        stack.Children.Add(img);
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(Small(Tr("🔍 كبّرها"), () => ShowBig(picture, marks)));
        if (_game != IntPtr.Zero) row.Children.Add(Small(Tr("🎯 فوق اللعبة"), () => ShowOnGame(marks)));
        stack.Children.Add(row);
        return stack;
    }

    static Button Small(string text, Action click)
    {
        var b = new Button { Content = text, Style = (Style)Application.Current.FindResource("Btn"), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 0), FontSize = 12 };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>
    /// The circles over the game itself for a few seconds. One small see-through window per circle that lets every
    /// click pass to the game: nothing is spread over the whole screen, and nothing moves.
    /// </summary>
    List<Window> ShowOnGame(List<AiMark> marks, bool offScreen = false)
    {
        ClearRings();
        var area = GameAssistant.Area(_game);
        double x0 = area.Left / _dpi.X, y0 = area.Top / _dpi.Y, w = area.Width / _dpi.X, h = area.Height / _dpi.Y;
        foreach (var m in marks)
        {
            var all = new Canvas { Width = w, Height = h, FlowDirection = FlowDirection.LeftToRight };
            var box = AddMark(all, m, w, h, false);
            box.Inflate(6, 6);
            Canvas.SetLeft(all, -box.Left);
            Canvas.SetTop(all, -box.Top);
            var cut = new Canvas { Width = box.Width, Height = box.Height, ClipToBounds = true, FlowDirection = FlowDirection.LeftToRight };
            cut.Children.Add(all);
            var ring = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false,
                ShowActivated = false, ResizeMode = ResizeMode.NoResize, IsHitTestVisible = false, Title = Tr("GameHUD دائرة"),
                Width = box.Width, Height = box.Height, Left = offScreen ? -6000 : x0 + box.Left, Top = offScreen ? 0 : y0 + box.Top, Content = cut,
            };
            ring.SourceInitialized += (_, _) => NoActivate(ring, clickThrough: true);
            _rings.Add(ring);
            ring.Show();
        }
        var shown = _rings.ToList();
        var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        end.Tick += (_, _) => { end.Stop(); foreach (var r in shown) { _rings.Remove(r); r.Close(); } };
        end.Start();
        return shown;
    }

    void ClearRings()
    {
        foreach (var r in _rings.ToList()) r.Close();
        _rings.Clear();
    }

    /// <summary>The picture beside the chat, as large as fits. A click on it closes it. Never takes the game's focus.</summary>
    Window ShowBig(byte[] picture, List<AiMark> marks, bool offScreen = false)
    {
        _big?.Close();
        double room = offScreen ? 1500 : Math.Max(400, Left - _screen.Left - 48);
        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false,
            ShowActivated = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, Cursor = Cursors.Hand,
            FontFamily = FontFamily, Foreground = Foreground, Title = Tr("GameHUD صورة"),
            Content = new Border { BorderBrush = R("Accent"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(6), Child = Marked(picture, marks, room, _screen.Height - 80) },
        };
        w.SourceInitialized += (_, _) => NoActivate(w);
        if (offScreen) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -6000; w.Top = 0; }
        else w.Loaded += (_, _) => { w.Left = _screen.Left + 24 + Math.Max(0, (room - w.ActualWidth) / 2); w.Top = _screen.Top + Math.Max(20, (_screen.Height - w.ActualHeight) / 2); };
        w.MouseLeftButtonUp += (_, _) => w.Close();
        w.Closed += (_, _) => { if (_big == w) _big = null; };
        _big = w;
        w.Show();
        return w;
    }

    static FrameworkElement Marked(byte[] picture, List<AiMark> marks, double maxWidth, double maxHeight)
    {
        var bmp = Decode(picture, maxWidth < 700 ? 700 : 0); // the small one doesn't need every pixel
        double scale = Math.Min(maxWidth / bmp.PixelWidth, maxHeight / bmp.PixelHeight);
        double w = bmp.PixelWidth * scale, h = bmp.PixelHeight * scale;
        bool small = maxWidth < 700;

        // Left to right whatever the chat is: a mirrored canvas would circle the wrong side.
        var canvas = new Canvas { Width = w, Height = h, ClipToBounds = true, FlowDirection = FlowDirection.LeftToRight };
        canvas.Children.Add(new Image { Source = bmp, Width = w, Height = h, Stretch = Stretch.Fill });
        foreach (var m in marks) AddMark(canvas, m, w, h, small);
        return canvas;
    }

    /// <summary>Draws one circle with its name on a picture (or a game) of this size; returns the space it takes. Guesses are orange and dashed.</summary>
    static Rect AddMark(Canvas canvas, AiMark m, double w, double h, bool small)
    {
        var color = new SolidColorBrush(m.Sure ? Color.FromRgb(0xFF, 0x3B, 0x30) : Color.FromRgb(0xE0, 0x7B, 0x00));
        string label = m.Sure ? m.Label : m.Label == "" ? Tr("مو متأكد") : m.Label + Tr(" (مو متأكد)");
        {
            double cx = (m.Left + m.Right) / 2 * w, cy = (m.Top + m.Bottom) / 2 * h;
            double min = small ? 13 : 26, pad = small ? 5 : 10;
            double rx = Math.Max(min, (m.Right - m.Left) * w / 2 + pad), ry = Math.Max(min, (m.Bottom - m.Top) * h / 2 + pad);
            if (Math.Max(rx, ry) < min * 2.5) rx = ry = Math.Max(rx, ry); // small things get a true circle
            void Ring(Brush brush, double thick, bool dashed)
            {
                var e = new System.Windows.Shapes.Ellipse { Width = rx * 2, Height = ry * 2, Stroke = brush, StrokeThickness = thick };
                if (dashed) e.StrokeDashArray = new DoubleCollection { 3, 1.5 };
                Canvas.SetLeft(e, cx - rx);
                Canvas.SetTop(e, cy - ry);
                canvas.Children.Add(e);
            }
            Ring(Brushes.Black, small ? 5 : 8, false); // dark edge, so it shows on red or bright places too
            Ring(color, small ? 2.5 : 4, !m.Sure);
            var space = new Rect(cx - rx, cy - ry, rx * 2, ry * 2);
            if (label == "") return space;
            var tag = new Border
            {
                Background = color, CornerRadius = new CornerRadius(4), Padding = new Thickness(small ? 5 : 8, 1, small ? 5 : 8, 2), MaxWidth = w * 0.7,
                Child = new TextBlock { Text = label, FontFamily = (FontFamily)Application.Current.FindResource("UiFont"), Foreground = Brushes.White, FontSize = small ? 11 : 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, FlowDirection = FlowDirection.RightToLeft },
            };
            tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = tag.DesiredSize;
            double y = cy + ry + 4;
            if (y + size.Height > h) y = cy - ry - 4 - size.Height;
            var at = new Rect(Math.Clamp(cx - size.Width / 2, 0, Math.Max(0, w - size.Width)), Math.Max(0, y), size.Width, size.Height);
            Canvas.SetLeft(tag, at.Left);
            Canvas.SetTop(tag, at.Top);
            canvas.Children.Add(tag);
            return Rect.Union(space, at);
        }
    }

    // ---------- what was said before ----------

    const int Page = 30;

    /// <summary>The end of the saved conversation; the rest comes page by page with a button.</summary>
    void ShowHistory()
    {
        _shown = _chat.Count;
        if (_shown == 0) return;
        ShowOlder();
        Loaded += (_, _) => _scroll.ScrollToEnd();
    }

    void ShowOlder()
    {
        if (_log.Children.Count > 0 && _log.Children[0] is Button old) _log.Children.Remove(old);
        int end = _shown, start = Math.Max(0, end - Page), at = 0;
        if (start > 0 && !_chat[start].User) start--; // don't start with an answer whose question is hidden
        for (int i = start; i < end; i++)
        {
            var t = _chat[i];
            if (i == start || t.When - _chat[i - 1].When > TimeSpan.FromHours(1))
                _log.Children.Insert(at++, new TextBlock { Text = When(t.When), Foreground = R("Dim"), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 8) });
            var about = _chat.Take(i).LastOrDefault(x => x.HasImage);
            _log.Children.Insert(at++, t.User ? UserBubble(t) : AnswerBubble(t, about));
        }
        _shown = start;
        if (start > 0)
        {
            var more = Small(Tr("⬆ الأقدم"), ShowOlder);
            more.HorizontalAlignment = HorizontalAlignment.Center;
            more.Margin = new Thickness(0, 0, 0, 8);
            _log.Children.Insert(0, more);
        }
    }

    static string When(DateTime t) => t.Date == DateTime.Today ? Tf($"اليوم {t:HH:mm}") : t.Date == DateTime.Today.AddDays(-1) ? Tf($"مبارح {t:HH:mm}") : $"{t:yyyy/MM/dd HH:mm}";

    /// <summary>A saved question, with its screenshot as a small picture (read from disk without holding up the window).</summary>
    FrameworkElement UserBubble(AiTurn t)
    {
        var bubble = Bubble(t.Text);
        if (!t.HasImage) return bubble;
        var img = new Image { Width = 130, Height = 73, Stretch = Stretch.UniformToFill };
        var frame = new Border { Child = img, Width = 130, Height = 73, Background = R("Card2"), CornerRadius = new CornerRadius(6), ClipToBounds = true, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4), ToolTip = Tr("اكبس لتكبّرها") };
        frame.MouseLeftButtonUp += async (_, _) => { if (await Task.Run(t.Picture) is { } full && IsLoaded) ShowBig(full, new()); };
        _ = Fill();
        async Task Fill()
        {
            var small = await Task.Run(() => { try { return t.Picture() is { } b ? Decode(b, 260) : null; } catch { return null; } });
            if (small != null) img.Source = small; else frame.Visibility = Visibility.Collapsed;
        }
        var both = new StackPanel();
        both.Children.Add(frame);
        both.Children.Add(bubble);
        return both;
    }

    FrameworkElement AnswerBubble(AiTurn t, AiTurn? about)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
        Render(text, t.Text);
        var box = new StackPanel();
        box.Children.Add(text);
        if (t.Marks is { Count: > 0 } marks && about != null)
        {
            var show = Small(Tr("🔍 الصورة مع الدوائر"), async () => { if (await Task.Run(about.Picture) is { } full && IsLoaded) ShowBig(full, marks); });
            show.HorizontalAlignment = HorizontalAlignment.Left;
            show.Margin = new Thickness(0, 6, 0, 0);
            box.Children.Add(show);
        }
        return AnswerFrame(box);
    }

    static Border AnswerFrame(UIElement child) =>
        new() { Background = R("Card"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(30, 0, 0, 10), Child = child };

    StackPanel AnswerBox(TextBlock text)
    {
        var box = new StackPanel();
        box.Children.Add(text);
        _log.Children.Add(AnswerFrame(box));
        return box;
    }

    static BitmapImage Decode(byte[] picture, int width = 0)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        if (width > 0) bmp.DecodePixelWidth = width;
        bmp.StreamSource = new MemoryStream(picture);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    static void NoActivate(Window w, bool clickThrough = false)
    {
        var h = new WindowInteropHelper(w).Handle;
        SetWindowLongPtr(h, -20, (IntPtr)((long)GetWindowLongPtr(h, -20) | 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */ | (clickThrough ? 0x20L /* TRANSPARENT */ : 0)));
    }

    /// <summary>Screenshots only: a real answer with its places drawn, small and large.</summary>
    public List<FrameworkElement> DemoMarks(byte[] picture, string answer)
    {
        var (text, marks) = GameAssistant.SplitMarks(answer);
        _log.Children.Add(Bubble("وين لازم روح هلق؟"));
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
        Render(tb, text);
        var box = new StackPanel();
        box.Children.Add(tb);
        box.Children.Add(Pointed(picture, marks));
        _log.Children.Add(new Border { Background = R("Card"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(30, 0, 0, 10), Child = box });
        var big = ShowBig(picture, marks, offScreen: true);
        return ShowOnGame(marks, offScreen: true).Append(big).Select(w => (FrameworkElement)w.Content).ToList();
    }

    /// <summary>Screenshots only: a made-up exchange, no network.</summary>
    public void Demo()
    {
        if (Content is Border { Child: DockPanel dock } && dock.Children.OfType<StackPanel>().SelectMany(x => x.Children.OfType<Button>()).FirstOrDefault(x => x.Content is string t && t.Contains("الموديل")) is { } mb)
            mb.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (Content is Border root) root.Effect = null; // the shadow's bounds throw the picture off
        _log.Children.Clear();
        _log.Children.Add(Bubble("شو نقاط ضعف هالبوس وكيف بغلبه؟"));
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
        Render(tb, "**Gladius** بيخاف من الـ **Holy**، وبيضرب نار.\n- لما يعوي بينقسم لـ 3 كلاب: ركّز عالأصلي اللي معه السيف.\n- ابعد عن الفيرس بولز، وادخل بعد السلسلة.\n- خود مقاومة نار قبل القتال.");
        _log.Children.Add(new Border { Background = R("Card"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(30, 0, 0, 10), Child = tb });
    }

    static Border Bubble(string text) =>
        new()
        {
            Background = R("Accent"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 30, 10), HorizontalAlignment = HorizontalAlignment.Left, // RTL: shows on the right
            Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = R("OnAccent"), FlowDirection = UiExt.SideOf(text) },
        };

    /// <summary>A little markdown: **bold**, "- " / "* " bullets, "#" headings.</summary>
    static void Render(TextBlock tb, string md)
    {
        tb.Inlines.Clear();
        tb.FlowDirection = UiExt.SideOf(md);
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
