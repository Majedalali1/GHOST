using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace GameHUD;

/// <summary>General → the app's look: a colour wheel for every part of the app, for the dark and the light look each.</summary>
public partial class ControlPanel
{
    static readonly (string Key, string Label, string What)[] ThemeParts =
    {
        ("Accent", Tr("اللون الأساسي"), Tr("الأزرار والمفاتيح والمختار")),
        ("Accent2", Tr("اللون التاني"), Tr("الرسوم والأشرطة والتدرّج")),
        ("Bg", Tr("الخلفية"), Tr("ورا كل شي")),
        ("Side", Tr("الشريط الجانبي"), Tr("القائمة الرئيسية")),
        ("Card", Tr("البطاقات"), Tr("المربعات الكبيرة")),
        ("Card2", Tr("الأزرار والخانات"), Tr("الأزرار العادية وخانات الكتابة")),
        ("Hover", Tr("التحديد"), Tr("المكان اللي واقف عليه")),
        ("Stroke", Tr("الحدود"), Tr("الخطوط حوالين البطاقات")),
        ("Text", Tr("الكتابة"), Tr("الكتابة الأساسية")),
        ("Dim", Tr("الكتابة الخفيفة"), Tr("الشرح والتفاصيل")),
        ("Warn", Tr("التنبيه"), Tr("التحذيرات")),
        ("Danger", Tr("الخطر"), Tr("الحذف والأخطاء")),
    };

    static string _themePart = "Accent"; // stays when the panel reopens
    bool _themeChanged;                  // other pages were built from the colours before

    /// <summary>Called on every page change: once colours were changed, the rest of the panel is rebuilt with them.</summary>
    bool RebuildForTheme()
    {
        if (!_themeChanged || CurrentPage is not { } page || page == "general") return false;
        _themeChanged = false;
        Dispatcher.BeginInvoke(() => _host.ReopenPanel(page));
        return true;
    }

    void BuildThemeColors()
    {
        ThemeColors.Children.Clear();
        var set = App.IsDark ? S.ThemeDark : S.ThemeLight;
        var markThemes = AddThemes();

        ThemeColors.Children.Add(new TextBlock { Text = Tr("الألوان"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
        ThemeColors.Children.Add(Dim(Tf($"اختار الجزء من القائمة، وحرّك عالدائرة: بيتغير قدامك دغري. هدول ألوان الوضع {(App.IsDark ? Tr("الليلي") : Tr("النهاري"))}، والوضع التاني إله ألوانه لحال.")).WithMargin(0, 0, 0, 10));

        var wheel = new ColorWheel(210) { VerticalAlignment = VerticalAlignment.Top };
        var list = new StackPanel { Margin = new Thickness(0, 0, 22, 0) };
        var marks = new Dictionary<string, TextBlock>();
        var rows = new Dictionary<string, Border>();
        // These stay readable whatever is picked, so there's always a way back.
        var warn = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 10, 0, 0) };
        var one = new Button { Style = (Style)FindResource("Btn"), Content = Tr("رجّع هاللون"), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 3, 0) };
        var all = new Button { Style = (Style)FindResource("Btn"), Content = Tr("رجّع الكل"), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(3, 0, 0, 0), ToolTip = Tr("كل ألوان هالوضع بترجع متل ما كانت") };
        var tint = new Button { Style = (Style)FindResource("Primary"), Content = Tr("لوّن الباقي على الأساسي"), Padding = new Thickness(8, 7, 8, 7), Margin = new Thickness(0, 14, 0, 6), ToolTip = Tr("الخلفية والبطاقات والكتابة بياخدوا نفس عيلة اللون الأساسي") };

        void Refresh()
        {
            foreach (var (key, _, _) in ThemeParts)
            {
                marks[key].Text = set.ContainsKey(key) ? App.Hex(key) : Tr("الأصلي");
                if (key == _themePart) rows[key].SetResourceReference(Border.BackgroundProperty, "Hover"); else rows[key].Background = Brushes.Transparent;
            }
            markThemes();
            one.IsEnabled = set.ContainsKey(_themePart);
            all.IsEnabled = set.Count > 0;
            var clear = new SolidColorBrush(App.Contrast(App.Shade("Text"), App.Shade("Card2")) >= 3 ? App.Shade("Text") : App.Readable(App.Shade("Card2")));
            one.Foreground = all.Foreground = clear;
            var hard = new[] { ("Text", "Card", Tr("الكتابة عالبطاقات")), ("Text", "Bg", Tr("الكتابة عالخلفية")), ("Text", "Card2", Tr("الكتابة عالأزرار")), ("Text", "Side", Tr("الكتابة بالشريط الجانبي")), ("Dim", "Card", Tr("الكتابة الخفيفة")) }
                .Where(x => App.Contrast(App.Shade(x.Item1), App.Shade(x.Item2)) < 3).Select(x => x.Item3).ToList();
            warn.Text = hard.Count == 0 ? "" : Tr("⚠ صعب تنقرا: ") + string.Join(Tr("، "), hard) + Tr(". غيّر لون الكتابة أو اللي وراها.");
            warn.Visibility = hard.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            warn.Foreground = new SolidColorBrush(App.Contrast(App.Shade("Warn"), App.Shade("Card")) >= 3 ? App.Shade("Warn") : App.Readable(App.Shade("Card")));
        }
        void Select(string key)
        {
            _themePart = key;
            wheel.Set(App.Shade(key));
            Refresh();
        }

        foreach (var (key, label, what) in ThemeParts)
        {
            var k = key;
            var dot = new Ellipse { Width = 22, Height = 22, StrokeThickness = 1.5, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(Shape.FillProperty, k);
            dot.SetResourceReference(Shape.StrokeProperty, "Edge");
            var mark = new TextBlock { Style = (Style)FindResource("DimText"), FlowDirection = FlowDirection.LeftToRight, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(mark, Dock.Right);
            marks[k] = mark;
            var words = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            words.Inlines.Add(new System.Windows.Documents.Run(label));
            var small = new System.Windows.Documents.Run("  " + what) { FontSize = 11 };
            small.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Dim");
            words.Inlines.Add(small);
            var line = new DockPanel();
            line.Children.Add(dot);
            line.Children.Add(mark);
            line.Children.Add(words);
            var row = new Border { Child = line, Padding = new Thickness(8, 5, 8, 5), CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            row.MouseLeftButtonUp += (_, _) => Select(k);
            rows[k] = row;
            list.Children.Add(row);
        }

        // Dragging asks for far more colours than can be shown: paint the newest one, at most ~30 times a second.
        Color? next = null;
        var paint = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
        void Paint(bool save)
        {
            paint.Stop();
            if (next is not { } c) return;
            next = null;
            if (!save && c == App.Shade(_themePart)) return;
            _host.SetThemeColor(_themePart, App.Hex(c), save);
            _themeChanged = true;
            Refresh();
        }
        paint.Tick += (_, _) => Paint(false);
        wheel.Picking += c => { next = c; if (!paint.IsEnabled) paint.Start(); };
        wheel.Picked += c =>
        {
            next = c;
            Paint(true);
        };

        one.Click += (_, _) => { _host.SetThemeColor(_themePart, null, true); _themeChanged = true; Select(_themePart); };
        all.Click += (_, _) => { _host.ResetThemeColors(); _themeChanged = true; Select(_themePart); };
        tint.Click += (_, _) => { _host.TintFromAccent(); _themeChanged = true; Select(_themePart); };

        var side = new StackPanel { Width = 210 };
        side.Children.Add(wheel);
        side.Children.Add(tint);
        var back = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        back.Children.Add(one);
        back.Children.Add(all);
        side.Children.Add(back);
        DockPanel.SetDock(side, Dock.Right);
        var body = new DockPanel();
        body.Children.Add(side);
        body.Children.Add(list);
        ThemeColors.Children.Add(body);
        ThemeColors.Children.Add(warn);
        _themeWheel = wheel;
        Select(_themePart);
    }

    /// <summary>Ready-made and saved themes, saving the colours of the moment, and themes as a code. Returns: mark the one in use.</summary>
    Action AddThemes()
    {
        var chips = new List<(Border Edge, UserTheme Theme)>();
        UserTheme Now() => new() { Dark = new(S.ThemeDark), Light = new(S.ThemeLight) };
        void Use(UserTheme t, string said = "")
        {
            _host.UseTheme(t);
            _themeChanged = true;
            // Someone who only coloured the dark look: say why nothing happens on the light one.
            var (here, there) = App.IsDark ? (t.Dark, t.Light) : (t.Light, t.Dark);
            if (here.Count == 0 && there.Count > 0) said = Tf($"«{t.Name}» ملوّن الوضع {(App.IsDark ? Tr("النهاري") : Tr("الليلي"))} بس. ") + said;
            _themeSaid = said;
            BuildThemeColors();
        }

        Border Chip(UserTheme t)
        {
            var c = App.IsDark ? t.Dark : t.Light;
            Brush Of(string key) { var b = new SolidColorBrush(App.ColorIn(c, key, App.IsDark)); b.Freeze(); return b; }
            var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var key in new[] { "Accent", "Accent2", "Text" }) dots.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = Of(key), Margin = new Thickness(2, 0, 2, 0) });
            var look = new Border { Background = Of("Card"), BorderBrush = Of("Stroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(4, 6, 4, 6), Child = dots, Margin = new Thickness(0, 0, 8, 0) };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(look);
            content.Children.Add(new TextBlock { Text = t.Name, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = (Style)FindResource("Btn"), Content = content, Padding = new Thickness(6, 5, 12, 5) };
            b.Click += (_, _) => Use(t);
            var edge = new Border { Child = b, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Margin = new Thickness(0, 0, 6, 6) };
            chips.Add((edge, t));
            return edge;
        }

        TextBlock Title(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
        Button Small(string text, string tip) => new() { Style = (Style)FindResource("Btn"), Content = text, ToolTip = tip, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 2, 4, 8), VerticalAlignment = VerticalAlignment.Center };

        ThemeColors.Children.Add(Title(Tr("ثيمات جاهزة")));
        var ready = new WrapPanel();
        foreach (var t in Themes.Ready) ready.Children.Add(Chip(t));
        ThemeColors.Children.Add(ready);

        var mineTitle = Title(Tr("ثيماتي"));
        mineTitle.Margin = new Thickness(0, 10, 0, 8);
        ThemeColors.Children.Add(mineTitle);
        var mine = new WrapPanel();
        foreach (var theme in S.MyThemes)
        {
            var t = theme;
            var copy = Small(Tr("انسخ الكود"), Tr("ابعته لصاحبك، وهو بيلصقه عنده هون"));
            copy.Click += (_, _) =>
            {
                // The clipboard can be held by another program for a moment.
                try { Clipboard.SetDataObject(Themes.ToCode(t), true); copy.Content = Tr("✓ انتسخ"); } catch { copy.Content = Tr("ما انتسخ، جرّب كمان مرة"); }
            };
            var del = Small(Tr("احذف"), Tf($"احذف «{t.Name}»"));
            bool sure = false;
            del.Click += (_, _) =>
            {
                if (!sure) { sure = true; del.Content = Tr("متأكد؟"); return; }
                S.MyThemes.Remove(t);
                S.Save();
                _themeSaid = Tf($"انحذف «{t.Name}».");
                BuildThemeColors();
            };
            del.MouseLeave += (_, _) => { sure = false; del.Content = Tr("احذف"); };
            var group = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 0) };
            group.Children.Add(Chip(t));
            group.Children.Add(copy);
            group.Children.Add(del);
            mine.Children.Add(group);
        }
        ThemeColors.Children.Add(S.MyThemes.Count > 0 ? mine : Dim(Tr("لسا ما حفظت ثيم. زبّط الألوان متل ما بدك، وسمّيها واحفظها هون.")).WithMargin(0, 0, 0, 8));

        FrameworkElement Line(string hint, string button, Action<string> go, int max)
        {
            var box = new TextBox { MaxLength = max };
            var over = new TextBlock { Text = hint, Style = (Style)FindResource("DimText"), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 11, 0), TextWrapping = TextWrapping.NoWrap };
            box.TextChanged += (_, _) => over.Visibility = box.Text == "" ? Visibility.Visible : Visibility.Collapsed;
            var b = new Button { Style = (Style)FindResource("Btn"), Content = button, Margin = new Thickness(8, 0, 0, 0) };
            b.Click += (_, _) => go(box.Text);
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; go(box.Text); } };
            DockPanel.SetDock(b, Dock.Right);
            var both = new Grid();
            both.Children.Add(box);
            both.Children.Add(over);
            var d = new DockPanel();
            d.Children.Add(b);
            d.Children.Add(both);
            return d;
        }
        var lines = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 2, 0, 0) };
        lines.Children.Add(Line(Tr("اسم لألوانك الحالية"), Tr("احفظها"), SaveTheme, 30).WithMargin(0, 0, 8, 0));
        lines.Children.Add(Line(Tr("الصق كود ثيم"), Tr("ضيفه"), AddCode, 1000).WithMargin(8, 0, 0, 0));
        ThemeColors.Children.Add(lines);

        void SaveTheme(string name)
        {
            // An empty name gets a number; a taken one too, so nothing saved before is written over.
            var t = Now().Copy(Themes.FreeName(Themes.CleanName(name), S.MyThemes.Concat(Themes.Ready)));
            S.MyThemes.Add(t);
            S.Save();
            _themeSaid = Tf($"✓ انحفظ «{t.Name}» بألوان الليلي والنهاري.");
            BuildThemeColors();
        }
        void AddCode(string text)
        {
            if (Themes.FromCode(text) is not { } t) { _themeSaid = Tr("هاد مو كود ثيم، أو ناقص منه شي. انسخه كله وجرّب."); BuildThemeColors(); return; }
            if (S.MyThemes.FirstOrDefault(x => x.SameColors(t)) is { } have) { Use(have, Tf($"هالثيم موجود عندك باسم «{have.Name}».")); return; }
            t.Name = Themes.FreeName(t.Name, S.MyThemes.Concat(Themes.Ready));
            S.MyThemes.Add(t);
            Use(t, Tf($"✓ انضاف «{t.Name}»."));
        }

        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 18), LastChildFill = true };
        if (S.ThemeUndo is { } undo)
        {
            var back = Small(Tr("↩ رجّع ألواني اللي قبل"), Tr("الألوان اللي كنت عاملها وما حفظتها"));
            back.Margin = new Thickness(0, 0, 10, 0);
            back.Click += (_, _) => Use(undo);
            foot.Children.Add(back);
        }
        foot.Children.Add(new TextBlock { Text = _themeSaid, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        if (S.ThemeUndo == null && _themeSaid == "") foot.Margin = new Thickness(0, 0, 0, 14);
        ThemeColors.Children.Add(foot);
        _themeSaid = "";
        _themeTools = (SaveTheme, AddCode, t => Use(t));

        return () =>
        {
            var now = Now();
            bool found = false;
            foreach (var (edge, t) in chips)
                if (!found && t.SameColors(now)) { found = true; edge.SetResourceReference(Border.BorderBrushProperty, "Accent"); }
                else edge.BorderBrush = Brushes.Transparent;
        };
    }

    static string _themeSaid = "";
    /// <summary>Test runs only: what the buttons do.</summary>
    internal (Action<string> Save, Action<string> AddCode, Action<UserTheme> Use) _themeTools;

    ColorWheel? _themeWheel;
    /// <summary>Test runs only.</summary>
    internal ColorWheel? ThemeWheel => _themeWheel;
}
