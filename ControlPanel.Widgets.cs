using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GameHUD;

/// <summary>The "Widgets" page: the list of desktop widgets, adding new ones, and editing the selected one with a live preview.</summary>
public partial class ControlPanel
{
    string? _widgetSel;
    WidgetView? _preview;
    DateTime _deleteArmed;
    bool _galleryBuilt;

    WidgetConfig? Sel => S.Widgets.FirstOrDefault(w => w.Id == _widgetSel);

    /// <summary>Opens the page with this widget selected (double-click on a widget).</summary>
    public void SelectWidget(string id)
    {
        _widgetSel = id;
        BuildWidgets();
    }

    void ShowWidget_Click(object sender, RoutedEventArgs e)
    {
        S.ShowWidget = ShowWidget.IsChecked == true;
        _host.WidgetsChanged();
    }

    void BuildWidgets()
    {
        if (!_galleryBuilt) BuildGallery();
        if (Sel == null) _widgetSel = S.Widgets.FirstOrDefault()?.Id;
        BuildWidgetList();
        BuildWidgetEditor();
    }

    void WidgetEdited(bool rebuildEditor = false)
    {
        _host.WidgetsChanged();
        if (Sel is WidgetConfig c) _preview?.Rebuild(c);
        UpdateWidgetPreview();
        BuildWidgetList();
        if (rebuildEditor) BuildWidgetEditor();
    }

    WidgetData PreviewData() => new(_host.Hw, _host.Net, _host.Batteries.Current, _host.Downloads.Current.FirstOrDefault());

    void UpdateWidgetPreview()
    {
        try { _preview?.Update(PreviewData()); } catch { }
    }

    // ---------- list & gallery ----------

    void BuildGallery()
    {
        _galleryBuilt = true;
        foreach (var k in WidgetKinds.All)
        {
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = k.Icon, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 20, Foreground = (Brush)FindResource("Accent2"), Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left });
            body.Children.Add(new TextBlock { Text = k.Name, FontWeight = FontWeights.SemiBold });
            body.Children.Add(new TextBlock { Text = k.Desc, Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0) });
            var b = new Button { Style = (Style)FindResource("Btn"), Content = body, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 10, 12, 10), HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
            var id = k.Id;
            b.Click += (_, _) =>
            {
                var c = WidgetConfig.Create(id);
                // Start from the look of the selected widget, so a set of widgets matches.
                if (Sel is WidgetConfig like)
                {
                    c.Style = like.Style; c.Accent = like.Accent; c.TextColor = like.TextColor; c.Background = like.Background;
                    c.Opacity = like.Opacity; c.Radius = like.Radius; c.Font = like.Font; c.Scale = like.Scale; c.Shadow = like.Shadow;
                }
                S.Widgets.Add(c);
                S.ShowWidget = true;
                ShowWidget.IsChecked = true;
                _widgetSel = c.Id;
                _host.WidgetsChanged();
                BuildWidgets();
            };
            KindGallery.Children.Add(b);
        }
    }

    void BuildWidgetList()
    {
        WidgetList.Children.Clear();
        if (S.Widgets.Count == 0)
        {
            WidgetList.Children.Add(new TextBlock { Text = Tr("ما في ولا ويدجت. اختار شكل من تحت لتضيفه."), Style = (Style)FindResource("DimText") });
            return;
        }
        int n = 0;
        foreach (var w in S.Widgets)
        {
            n++;
            var k = WidgetKinds.Get(w.Kind);
            bool sel = w.Id == _widgetSel;
            var row = new Border
            {
                Background = (Brush)FindResource(sel ? "Hover" : "Card2"), CornerRadius = new CornerRadius(10),
                BorderBrush = sel ? (Brush)FindResource("Accent") : Brushes.Transparent, BorderThickness = new Thickness(1.5),
                Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand,
            };
            var d = new DockPanel();
            var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = w.Enabled, Margin = new Thickness(0), ToolTip = Tr("إظهار / إخفاء"), VerticalAlignment = VerticalAlignment.Center };
            sw.Click += (_, _) => { w.Enabled = sw.IsChecked == true; _host.WidgetsChanged(); };
            DockPanel.SetDock(sw, Dock.Right);
            d.Children.Add(sw);
            var dot = new Ellipse { Width = 10, Height = 10, Fill = OverlayWindow.B(w.Accent), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            d.Children.Add(dot);
            var icon = new TextBlock { Text = k.Icon, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 15, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            d.Children.Add(icon);
            var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            name.Inlines.Add(new System.Windows.Documents.Run($"{n}. {k.Name}") { FontWeight = FontWeights.SemiBold });
            string style = WidgetKinds.Styles.FirstOrDefault(s => s.Id == w.Style).Name ?? w.Style;
            name.Inlines.Add(new System.Windows.Documents.Run($"   ·  {style}  ·  {w.Scale * 100:0}%" + (w.Locked ? "  ·  🔒" : "") + (w.Enabled ? "" : Tr("  ·  مخفي"))) { Foreground = (Brush)FindResource("Dim") });
            d.Children.Add(name);
            row.Child = d;
            var id = w.Id;
            row.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject o && IsInside(o, sw)) return;
                _widgetSel = id;
                BuildWidgets();
            };
            WidgetList.Children.Add(row);
        }
    }

    static bool IsInside(DependencyObject o, DependencyObject parent)
    {
        // Text runs aren't visuals: step through them by the logical tree.
        for (var x = o; x != null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x == parent) return true;
        return false;
    }

    // ---------- editor ----------

    void BuildWidgetEditor()
    {
        WidgetEditor.Children.Clear();
        var c = Sel;
        WidgetEditorCard.Visibility = c == null ? Visibility.Collapsed : Visibility.Visible;
        if (c == null) { _preview = null; return; }
        var kind = WidgetKinds.Get(c.Kind);
        bool was = _loading;
        _loading = true;

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actions, Dock.Right);
        actions.Children.Add(IconButton("\uE8C8", Tr("نسخة"), () =>
        {
            var copy = c.Copy();
            S.Widgets.Insert(S.Widgets.IndexOf(c) + 1, copy);
            _widgetSel = copy.Id;
            _host.WidgetsChanged();
            BuildWidgets();
        }));
        actions.Children.Add(IconButton("\uE81D", Tr("رجّعه للزاوية"), () => { c.Left = c.Top = null; WidgetEdited(); }));
        Button? del = null;
        del = IconButton("\uE74D", Tr("حذف"), () =>
        {
            if ((DateTime.UtcNow - _deleteArmed).TotalSeconds > 4)
            {
                _deleteArmed = DateTime.UtcNow;
                SetIconButtonText(del!, Tr("اضغط كمان مرة للتأكيد"));
                return;
            }
            _deleteArmed = default;
            S.Widgets.Remove(c);
            _widgetSel = null;
            _host.WidgetsChanged();
            BuildWidgets();
        }, danger: true);
        actions.Children.Add(del);
        head.Children.Add(actions);
        head.Children.Add(new TextBlock { Text = Tf($"تعديل: {kind.Name}"), Style = (Style)FindResource("H2"), Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center });
        WidgetEditor.Children.Add(head);

        // Live preview, on a wallpaper-like background.
        _preview = new WidgetView(c);
        _preview.Update(PreviewData());
        var stage = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(10), MinHeight = 150, Margin = new Thickness(0, 0, 0, 16),
            Background = new LinearGradientBrush(Color.FromRgb(0x1B, 0x2A, 0x4A), Color.FromRgb(0x4A, 0x24, 0x3A), 25),
            Child = new Viewbox { Child = _preview, StretchDirection = StretchDirection.DownOnly, MaxHeight = 380, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        WidgetEditor.Children.Add(stage);

        // Kind
        Section(Tr("الشكل"), first: true);
        var kinds = new UniformGrid { Columns = 4 };
        foreach (var k in WidgetKinds.All)
        {
            var id = k.Id;
            var rb = SegButton(k.Name, "wkind", c.Kind == id, () =>
            {
                c.Kind = id;
                c.Items = new(WidgetKinds.Get(id).DefaultItems);
                WidgetEdited(true);
            });
            kinds.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }
        WidgetEditor.Children.Add(kinds);

        // Style
        Section(Tr("الستايل"));
        var styles = new UniformGrid { Columns = 5 };
        foreach (var (id, name) in WidgetKinds.Styles)
        {
            var sid = id;
            var rb = SegButton(name, "wstyle", c.Style == sid, () =>
            {
                bool wasLight = c.Style == "Light";
                c.Style = sid;
                // The light card needs dark text and the others light text; swap them when crossing over.
                if (sid == "Light" && !wasLight) { c.TextColor = "#1F2937"; c.Background = "#F8FAFC"; c.Opacity = Math.Max(c.Opacity, 0.9); }
                else if (sid != "Light" && wasLight) { c.TextColor = "#ECEEF2"; c.Background = "#0F1115"; c.Opacity = 0.72; }
                WidgetEdited(true);
            });
            styles.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }
        WidgetEditor.Children.Add(styles);

        // Colors
        Section(Tr("الألوان"));
        var accents = new WrapPanel();
        foreach (var (name, hex) in WidgetKinds.Accents)
        {
            var h = hex;
            bool on = string.Equals(c.Accent, hex, StringComparison.OrdinalIgnoreCase);
            var dot = new Button
            {
                Width = 30, Height = 30, Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand, ToolTip = name,
                Template = DotTemplate(hex, on),
            };
            dot.Click += (_, _) => { c.Accent = h; WidgetEdited(true); };
            accents.Children.Add(dot);
        }
        WidgetEditor.Children.Add(accents);
        var colorRows = new UniformGrid { Columns = 3, Margin = new Thickness(0, 4, 0, 0) };
        colorRows.Children.Add(ColorRow(Tr("اللون الأساسي"), () => c.Accent, v => c.Accent = v));
        colorRows.Children.Add(ColorRow(Tr("النص"), () => c.TextColor, v => c.TextColor = v));
        colorRows.Children.Add(ColorRow(Tr("الخلفية"), () => c.Background, v => c.Background = v));
        WidgetEditor.Children.Add(colorRows);

        // Size, background, corners
        Section(Tr("الحجم والخلفية"));
        var sliders = new UniformGrid { Columns = 3 };
        sliders.Children.Add(SliderBox(Tr("الحجم"), 0.6, 2.0, c.Scale, v => $"{v * 100:0}%", v => c.Scale = Math.Round(v, 2)));
        sliders.Children.Add(SliderBox(Tr("غمق الخلفية"), 0, 1, c.Opacity, v => $"{v * 100:0}%", v => c.Opacity = Math.Round(v, 2)));
        sliders.Children.Add(SliderBox(Tr("دوران الحواف"), 0, 32, c.Radius, v => $"{v:0}", v => c.Radius = Math.Round(v)));
        WidgetEditor.Children.Add(sliders);

        // Font
        Section(Tr("الخط"));
        var fonts = new UniformGrid { Columns = 4 };
        foreach (var (family, name) in WidgetKinds.Fonts)
        {
            var f = family;
            var rb = SegButton(name, "wfont", c.Font == f, () => { c.Font = f; WidgetEdited(); });
            rb.FontFamily = new FontFamily(f + ", Segoe UI");
            fonts.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }
        WidgetEditor.Children.Add(fonts);

        // What it shows
        if (kind.Items.Length > 0)
        {
            Section(Tr("شو يظهر فيه"));
            var items = new UniformGrid { Columns = 3 };
            foreach (var key in kind.Items)
            {
                var k2 = key;
                var tick = new CheckBox { Style = (Style)FindResource("Tick"), IsChecked = c.Has(key), VerticalAlignment = VerticalAlignment.Center };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 5), Background = Brushes.Transparent, Cursor = Cursors.Hand };
                row.Children.Add(tick);
                row.Children.Add(new TextBlock { Text = WidgetKinds.ItemNames.GetValueOrDefault(key, key), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                void Toggle(bool on)
                {
                    c.Items.Remove(k2);
                    // Keep the kind's own order.
                    if (on) c.Items = kind.Items.Where(i => i == k2 || c.Items.Contains(i)).ToList();
                    WidgetEdited();
                }
                tick.Click += (_, _) => Toggle(tick.IsChecked == true);
                row.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is DependencyObject o && IsInside(o, tick)) return; tick.IsChecked = tick.IsChecked != true; Toggle(tick.IsChecked == true); };
                items.Children.Add(row);
            }
            WidgetEditor.Children.Add(items);
        }

        // Options
        Section(Tr("خيارات"));
        var opts = new UniformGrid { Columns = 2 };
        bool clock = c.Kind is "Dashboard" or "Clock" or "Pill";
        bool dates = c.Kind is "Dashboard" or "Clock" or "Prayer";
        if (clock) opts.Children.Add(Switch(Tr("نظام 24 ساعة"), c.Clock24, v => c.Clock24 = v));
        if (clock) opts.Children.Add(Switch(Tr("إظهار الثواني"), c.Seconds, v => c.Seconds = v));
        if (dates) opts.Children.Add(Switch(Tr("التاريخ الهجري"), c.Hijri, v => c.Hijri = v));
        opts.Children.Add(Switch(Tr("لون أحمر / برتقالي لما يسخن أو يمتلي"), c.HeatColors, v => c.HeatColors = v));
        if (c.Style is not ("Minimal" or "Neon")) opts.Children.Add(Switch(Tr("ظل تحت الكرت"), c.Shadow, v => c.Shadow = v));
        opts.Children.Add(Switch(Tr("قفل المكان (ما بيتحرك بالسحب)"), c.Locked, v => c.Locked = v));
        WidgetEditor.Children.Add(opts);

        _loading = was;
    }

    void Section(string title, bool first = false) =>
        WidgetEditor.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("H2"), Margin = new Thickness(0, first ? 0 : 18, 0, 8) });

    RadioButton SegButton(string text, string group, bool on, Action pick)
    {
        var rb = new RadioButton { Style = (Style)FindResource("Seg"), GroupName = group, Content = text, IsChecked = on, FlowDirection = Dir };
        if (!Rtl && text.Length > 8) rb.Padding = new Thickness(6, 6, 6, 6); // the longer words of English in the same buttons
        rb.Checked += (_, _) => { if (!_loading) pick(); };
        return rb;
    }

    CheckBox Switch(string text, bool on, Action<bool> set)
    {
        var cb = new CheckBox { Style = (Style)FindResource("Switch"), Content = text, IsChecked = on, Margin = new Thickness(0, 5, 24, 5) };
        cb.Click += (_, _) => { set(cb.IsChecked == true); WidgetEdited(); };
        return cb;
    }

    FrameworkElement SliderBox(string label, double min, double max, double value, Func<double, string> fmt, Action<double> set)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
        var d = new DockPanel();
        var val = new TextBlock { Text = fmt(value), Foreground = (Brush)FindResource("Dim"), FlowDirection = FlowDirection.LeftToRight };
        DockPanel.SetDock(val, Dock.Right);
        d.Children.Add(val);
        d.Children.Add(new TextBlock { Text = label });
        p.Children.Add(d);
        var s = new Slider { Minimum = min, Maximum = max, Value = value, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 6, 0, 0) };
        s.ValueChanged += (_, e) =>
        {
            val.Text = fmt(e.NewValue);
            if (_loading) return;
            set(e.NewValue);
            _host.WidgetsChanged();
            if (Sel is WidgetConfig c) _preview?.Rebuild(c);
        };
        // The list line shows the size; refresh it once the drag ends.
        s.PreviewMouseLeftButtonUp += (_, _) => BuildWidgetList();
        p.Children.Add(s);
        return p;
    }

    FrameworkElement ColorRow(string label, Func<string> get, Action<string> set)
    {
        var sw = new Button { Width = 28, Height = 28, Cursor = Cursors.Hand, Template = SwatchTemplate(get()), Margin = new Thickness(0, 0, 10, 0) };
        var row = new DockPanel { Margin = new Thickness(0, 4, 24, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        row.Children.Add(sw);
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        void Open()
        {
            _colorTarget = v => { set(v); WidgetEdited(true); };
            HexBox.Text = get().ToUpperInvariant();
            ColorPopup.PlacementTarget = sw;
            ColorPopup.IsOpen = true;
        }
        sw.Click += (_, _) => Open();
        row.MouseLeftButtonUp += (_, _) => Open();
        return row;
    }

    Button IconButton(string glyph, string text, Action click, bool danger = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), Margin = new Thickness(0, 1, 6, 0) });
        content.Children.Add(new TextBlock { Text = text });
        var b = new Button { Style = (Style)FindResource(danger ? "DangerBtn" : "Btn"), Content = content, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 5, 10, 5) };
        b.Click += (_, _) => click();
        return b;
    }

    static void SetIconButtonText(Button b, string text)
    {
        if (b.Content is StackPanel p && p.Children.Count > 1 && p.Children[1] is TextBlock t) t.Text = text;
    }

    static ControlTemplate DotTemplate(string hex, bool on)
    {
        var t = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.BackgroundProperty, OverlayWindow.B(hex));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(15));
        bd.SetValue(Border.BorderBrushProperty, on ? Brushes.White : OverlayWindow.B("#40FFFFFF"));
        bd.SetValue(Border.BorderThicknessProperty, new Thickness(on ? 3 : 1));
        t.VisualTree = bd;
        return t;
    }
}
