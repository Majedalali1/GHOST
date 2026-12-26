using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GameHUD;

/// <summary>Six sections in the sidebar, each with its pages as tabs on top, plus search (Ctrl+K) and light/dark.</summary>
public partial class ControlPanel
{
    sealed record Sub(string Page, string Label, RadioButton Nav);
    sealed record NavSection(string Id, RadioButton Button, Sub[] Subs);

    List<NavSection> _sections = new();
    readonly Dictionary<string, Sub> _lastSub = new();
    bool _syncing;

    /// <summary>What search finds: page, its name, and words people would type for it.</summary>
    static readonly (string Page, string Words)[] SearchWords =
    {
        ("home", Tr("الرئيسية نظرة عامة ملخص")),
        ("library", Tr("مكتبة الألعاب العاب شغل لعبة steam ستيم epic")),
        ("sessions", Tr("الجلسات التقرير ساعات اللعب فريمات تقرير اسبوعي")),
        ("assist", Tr("مساعد اللعب ذكاء اصطناعي جيميناي gemini ai شات لغز بوس مساعدة شرح")),
        ("saves", Tr("نسخ الحفظ سيف save backup نسخة احتياطية ملفات الحفظ")),
        ("boost", Tr("وضع اللعب تجميد البرامج boost")),
        ("lab", Tr("مختبر الإعدادات تجربة اعدادات windows")),
        ("gpu", Tr("الكرت اوفركلوك أوفركلوك مراوح الكرت تردد حد الاستهلاك اختبار ثبات stress nvidia بروفايل")),
        ("board", Tr("مراوح الكيس المضخة البورد pump fan منحنى سرعة المراوح")),
        ("health", Tr("صحة الجهاز حرارة بطاريات الماوس الكونترولر")),
        ("check", Tr("فحص الجهاز مشاكل تشخيص")),
        ("apps", Tr("البرامج والذاكرة رام ram vram سكّر برامج")),
        ("tools", Tr("برامج الإقلاع startup تشغيل مع ويندوز زبالة مهام مجدولة")),
        ("clean", Tr("التنظيف تنظيف ملفات مؤقتة كاش شيدرات سلة مساحة القرص temp")),
        ("net", Tr("النت بنق ping سرعة النت تحميل vpn شبكة")),
        ("look", Tr("الشكل والألوان hud الأوفرلي ثيمات")),
        ("wall", Tr("الخلفيات خلفية متحركة لايف live wallpaper engine فيديو سطح المكتب gif 4k 8k")),
        ("widgets", Tr("الويدجت سطح المكتب ساعة widget")),
        ("alerts", Tr("التنبيهات الصلاة مواقيت اذان تنبيه مدينة موقع")),
        ("light", Tr("الإضاءة rgb برق ترحيبية الوان البورد")),
        ("general", Tr("عام التحديث الوضع الليلي النهاري ثيم داكن فاتح ألوان الوان لون دائرة شكل البرنامج ثيمات جاهزة كود مشاركة نسخة احتياطية استرجاع فورمات backup اختصارات تشغيل مع ويندوز بلّغ بلاغ مشكلة خطأ عطل")),
        ("phone", Tr("شاشة الموبايل الجوال تلفون qr")),
    };

    void InitNav()
    {
        _sections = new()
        {
            new NavSection("home", SecHome, new[] { new Sub("home", Tr("نظرة عامة"), NavHome) }),
            new NavSection("games", SecGames, new[] { new Sub("library", Tr("المكتبة"), NavLibrary), new Sub("sessions", Tr("الجلسات والتقرير"), NavSessions), new Sub("assist", Tr("المساعد"), NavAssist), new Sub("saves", Tr("نسخ الحفظ"), NavSaves), new Sub("boost", Tr("وضع اللعب"), NavBoost), new Sub("lab", Tr("مختبر الإعدادات"), NavLab) }),
            new NavSection("perf", SecPerf, new[] { new Sub("gpu", Tr("الكرت"), NavGpu), new Sub("board", Tr("مراوح الكيس والمضخة"), NavBoard), new Sub("health", Tr("صحة الجهاز"), NavHealth), new Sub("check", Tr("فحص الجهاز"), NavCheck) }),
            new NavSection("system", SecSystem, new[] { new Sub("apps", Tr("البرامج والذاكرة"), NavApps), new Sub("tools", Tr("برامج الإقلاع"), NavTools), new Sub("clean", Tr("التنظيف"), NavClean), new Sub("net", Tr("النت"), NavNet) }),
            new NavSection("look", SecLook, new[] { new Sub("look", Tr("الـ HUD"), NavLook), new Sub("wall", Tr("الخلفيات"), NavWall), new Sub("widgets", Tr("الويدجت"), NavWidgets), new Sub("alerts", Tr("التنبيهات والصلاة"), NavAlerts), new Sub("light", Tr("الإضاءة"), NavLight) }),
            new NavSection("settings", SecSettings, new[] { new Sub("general", Tr("عام"), NavGeneral), new Sub("phone", Tr("شاشة الموبايل"), NavPhone) }),
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        };
        SearchBox.GotFocus += (_, _) => SearchHint.Visibility = Visibility.Collapsed;
        SearchBox.LostFocus += (_, _) => SearchHint.Visibility = SearchBox.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        UpdateThemeButton();
        BuildLanguages();
        BuildReport();
        BuildThemeSegs();
        BuildGlass();
        BuildThemeColors();
        BuildBackup();
    }

    void Section_Click(object sender, RoutedEventArgs e)
    {
        var sec = _sections.FirstOrDefault(s => s.Button == sender);
        if (sec == null) return;
        var sub = _lastSub.TryGetValue(sec.Id, out var last) ? last : sec.Subs[0];
        if (sub.Nav.IsChecked == true) SyncNav(); else sub.Nav.IsChecked = true;
    }

    /// <summary>After any page change: light up its section and show that section's tabs.</summary>
    void SyncNav()
    {
        if (_syncing || _sections.Count == 0) return;
        _syncing = true;
        try
        {
            NavSection? cur = null; Sub? curSub = null;
            foreach (var s in _sections)
                foreach (var sub in s.Subs)
                    if (sub.Nav.IsChecked == true) { cur = s; curSub = sub; }
            if (cur == null || curSub == null) return;
            _lastSub[cur.Id] = curSub;
            cur.Button.IsChecked = true;
            SubTabs.Children.Clear();
            SubTabBar.Visibility = cur.Subs.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var sub in cur.Subs)
            {
                var target = sub;
                var rb = new RadioButton
                {
                    Style = (Style)FindResource("Seg"), GroupName = "subtab", Content = sub.Label, IsChecked = sub == curSub,
                    FlowDirection = Dir, Padding = new Thickness(14, 6, 14, 6),
                };
                rb.Checked += (_, _) => { if (!_syncing) target.Nav.IsChecked = true; };
                SubTabs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(0, 0, 6, 0), Child = rb, MinWidth = 96 });
            }
            PageScroll.ScrollToTop();
        }
        finally { _syncing = false; }
    }

    // ---------- search ----------

    void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        string q = SearchBox.Text.Trim();
        SearchResults.Children.Clear();
        if (q == "") { SearchPopup.IsOpen = false; return; }
        var words = Lang.Plain(q).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hits = SearchWords
            .Select(w => (w.Page, All: Lang.Plain(w.Words + " " + LabelOf(w.Page)))).Select(w => (w.Page, Score: words.Count(w.All.Contains)))
            .Where(h => h.Score > 0).OrderByDescending(h => h.Score).Take(6).ToList();
        if (hits.Count == 0)
            SearchResults.Children.Add(new TextBlock { Text = Tr("ما لقيت شي"), Style = (Style)FindResource("DimText"), Margin = new Thickness(10, 8, 10, 8) });
        foreach (var (page, _) in hits)
        {
            var p = page;
            var sec = _sections.First(s => s.Subs.Any(x => x.Page == p));
            var row = new Button { Style = (Style)FindResource("Btn"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 1, 0, 1), BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            var sp = new DockPanel();
            var where = new TextBlock { Text = sec.Button.Content?.ToString(), Style = (Style)FindResource("DimText"), Margin = new Thickness(10, 0, 0, 0) };
            DockPanel.SetDock(where, Dock.Right);
            sp.Children.Add(where);
            sp.Children.Add(new TextBlock { Text = LabelOf(p), FontWeight = FontWeights.SemiBold });
            row.Content = sp;
            row.Background = Brushes.Transparent; // as in the menus: lit only under the mouse
            row.Resources["BtnRim"] = Brushes.Transparent;
            row.MouseEnter += (_, _) => row.SetResourceReference(BackgroundProperty, "Hover");
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.Click += (_, _) => GoSearch(p);
            SearchResults.Children.Add(row);
        }
        SearchPopup.IsOpen = true;
    }

    void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { SearchBox.Text = ""; SearchPopup.IsOpen = false; Keyboard.ClearFocus(); e.Handled = true; }
        else if (e.Key == Key.Enter && SearchResults.Children.OfType<Button>().FirstOrDefault() is { } first)
        {
            first.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            e.Handled = true;
        }
    }

    void GoSearch(string page)
    {
        SearchPopup.IsOpen = false;
        SearchBox.Text = "";
        SearchHint.Visibility = Visibility.Visible;
        ShowPage(page);
    }

    string LabelOf(string page) => _sections.SelectMany(s => s.Subs).FirstOrDefault(x => x.Page == page)?.Label ?? page;

    // ---------- language ----------

    /// <summary>Written so that someone who can't read the program's language finds it.</summary>
    void BuildLanguages()
    {
        LangLabel.Text = LangTitle.Text = Rtl ? "اللغة · Language" : "Language · اللغة";
        LangSegs.Children.Clear();
        foreach (var (id, name) in Lang.All)
        {
            var l = id;
            var rb = SegButton(name, "lang", Code == l, () => _host.SetLanguage(l));
            rb.FlowDirection = UiExt.DirectionOf(name);
            LangSegs.Children.Add(rb);
        }
    }

    void Lang_Click(object sender, RoutedEventArgs e) => LangMenu().IsOpen = true;

    internal ContextMenu LangMenu()
    {
        var menu = NewMenu();
        // Right above its button and as wide; the menu has a margin of 20 around it for its shadow.
        (menu.PlacementTarget, menu.Placement, menu.MinWidth, menu.HorizontalOffset, menu.VerticalOffset) = (LangButton, PlacementMode.Top, LangButton.ActualWidth + 40, -20, 14);
        foreach (var (id, name) in Lang.All)
        {
            var l = id;
            var mi = new MenuItem { Header = new TextBlock { Text = name, FlowDirection = UiExt.DirectionOf(name), HorizontalAlignment = HorizontalAlignment.Left }, IsChecked = Code == l };
            mi.Click += (_, _) => _host.SetLanguage(l);
            menu.Items.Add(mi);
        }
        return menu;
    }

    // ---------- light / dark ----------

    void Theme_Click(object sender, RoutedEventArgs e) => _host.SetTheme(App.IsDark ? "light" : "dark");

    void UpdateThemeButton()
    {
        ThemeIcon.Text = App.IsDark ? "\uE706" : "\uE708"; // sun / moon
        ThemeLabel.Text = App.IsDark ? Tr("الوضع النهاري") : Tr("الوضع الليلي");
    }

    void BuildThemeSegs()
    {
        ThemeSegs.Children.Clear();
        foreach (var (id, name) in new[] { ("dark", Tr("ليلي (داكن)")), ("light", Tr("نهاري (فاتح)")), ("auto", Tr("حسب ويندوز")) })
        {
            var t = id;
            var rb = SegButton(name, "theme", S.Theme == t, () => _host.SetTheme(t));
            ThemeSegs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }
    }

    /// <summary>The page that's showing, to come back to it after the theme changes.</summary>
    public string CurrentPage => _sections.SelectMany(s => s.Subs).FirstOrDefault(x => x.Nav.IsChecked == true)?.Page ?? "home";
}
