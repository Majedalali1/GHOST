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
        ("home", "الرئيسية نظرة عامة ملخص"),
        ("library", "مكتبة الألعاب العاب شغل لعبة steam ستيم epic"),
        ("sessions", "الجلسات التقرير ساعات اللعب فريمات تقرير اسبوعي"),
        ("assist", "مساعد اللعب ذكاء اصطناعي جيميناي gemini ai شات لغز بوس مساعدة شرح"),
        ("saves", "نسخ الحفظ سيف save backup نسخة احتياطية ملفات الحفظ"),
        ("boost", "وضع اللعب تجميد البرامج boost"),
        ("lab", "مختبر الإعدادات تجربة اعدادات windows"),
        ("gpu", "الكرت اوفركلوك أوفركلوك مراوح الكرت تردد حد الاستهلاك اختبار ثبات stress nvidia بروفايل"),
        ("board", "مراوح الكيس المضخة البورد pump fan منحنى سرعة المراوح"),
        ("health", "صحة الجهاز حرارة بطاريات الماوس الكونترولر"),
        ("check", "فحص الجهاز مشاكل تشخيص"),
        ("apps", "البرامج والذاكرة رام ram vram سكّر برامج"),
        ("tools", "برامج الإقلاع startup تشغيل مع ويندوز زبالة مهام مجدولة"),
        ("clean", "التنظيف تنظيف ملفات مؤقتة كاش شيدرات سلة مساحة القرص temp"),
        ("net", "النت بنق ping سرعة النت تحميل vpn شبكة"),
        ("look", "الشكل والألوان hud الأوفرلي ثيمات"),
        ("wall", "الخلفيات خلفية متحركة لايف live wallpaper engine فيديو سطح المكتب gif 4k 8k"),
        ("widgets", "الويدجت سطح المكتب ساعة widget"),
        ("alerts", "التنبيهات الصلاة مواقيت اذان تنبيه"),
        ("light", "الإضاءة rgb برق ترحيبية الوان البورد"),
        ("general", "عام التحديث الوضع الليلي النهاري ثيم داكن فاتح ألوان الوان لون دائرة شكل البرنامج ثيمات جاهزة كود مشاركة نسخة احتياطية استرجاع فورمات backup اختصارات تشغيل مع ويندوز"),
        ("phone", "شاشة الموبايل الجوال تلفون qr"),
    };

    void InitNav()
    {
        _sections = new()
        {
            new NavSection("home", SecHome, new[] { new Sub("home", "نظرة عامة", NavHome) }),
            new NavSection("games", SecGames, new[] { new Sub("library", "المكتبة", NavLibrary), new Sub("sessions", "الجلسات والتقرير", NavSessions), new Sub("assist", "المساعد", NavAssist), new Sub("saves", "نسخ الحفظ", NavSaves), new Sub("boost", "وضع اللعب", NavBoost), new Sub("lab", "مختبر الإعدادات", NavLab) }),
            new NavSection("perf", SecPerf, new[] { new Sub("gpu", "الكرت", NavGpu), new Sub("board", "مراوح الكيس والمضخة", NavBoard), new Sub("health", "صحة الجهاز", NavHealth), new Sub("check", "فحص الجهاز", NavCheck) }),
            new NavSection("system", SecSystem, new[] { new Sub("apps", "البرامج والذاكرة", NavApps), new Sub("tools", "برامج الإقلاع", NavTools), new Sub("clean", "التنظيف", NavClean), new Sub("net", "النت", NavNet) }),
            new NavSection("look", SecLook, new[] { new Sub("look", "الـ HUD", NavLook), new Sub("wall", "الخلفيات", NavWall), new Sub("widgets", "الويدجت", NavWidgets), new Sub("alerts", "التنبيهات والصلاة", NavAlerts), new Sub("light", "الإضاءة", NavLight) }),
            new NavSection("settings", SecSettings, new[] { new Sub("general", "عام", NavGeneral), new Sub("phone", "شاشة الموبايل", NavPhone) }),
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        };
        SearchBox.GotFocus += (_, _) => SearchHint.Visibility = Visibility.Collapsed;
        SearchBox.LostFocus += (_, _) => SearchHint.Visibility = SearchBox.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        UpdateThemeButton();
        BuildThemeSegs();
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
                    FlowDirection = FlowDirection.RightToLeft, Padding = new Thickness(14, 6, 14, 6),
                };
                rb.Checked += (_, _) => { if (!_syncing) target.Nav.IsChecked = true; };
                SubTabs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 6, 0), Child = rb, MinWidth = 96 });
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
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hits = SearchWords
            .Select(w => (w.Page, Score: words.Count(x => w.Words.Contains(x, StringComparison.OrdinalIgnoreCase) || LabelOf(w.Page).Contains(x, StringComparison.OrdinalIgnoreCase))))
            .Where(h => h.Score > 0).OrderByDescending(h => h.Score).Take(6).ToList();
        if (hits.Count == 0)
            SearchResults.Children.Add(new TextBlock { Text = "ما لقيت شي", Style = (Style)FindResource("DimText"), Margin = new Thickness(10, 8, 10, 8) });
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

    // ---------- light / dark ----------

    void Theme_Click(object sender, RoutedEventArgs e) => _host.SetTheme(App.IsDark ? "light" : "dark");

    void UpdateThemeButton()
    {
        ThemeIcon.Text = App.IsDark ? "\uE706" : "\uE708"; // sun / moon
        ThemeLabel.Text = App.IsDark ? "الوضع النهاري" : "الوضع الليلي";
    }

    void BuildThemeSegs()
    {
        ThemeSegs.Children.Clear();
        foreach (var (id, name) in new[] { ("dark", "ليلي (داكن)"), ("light", "نهاري (فاتح)"), ("auto", "حسب ويندوز") })
        {
            var t = id;
            var rb = SegButton(name, "theme", S.Theme == t, () => _host.SetTheme(t));
            ThemeSegs.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(8), Margin = new Thickness(2), Child = rb });
        }
    }

    /// <summary>The page that's showing, to come back to it after the theme changes.</summary>
    public string CurrentPage => _sections.SelectMany(s => s.Subs).FirstOrDefault(x => x.Nav.IsChecked == true)?.Page ?? "home";
}
