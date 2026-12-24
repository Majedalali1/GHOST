using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameHUD;

/// <summary>The game library page: every installed game from every store, as cover cards; click to play.</summary>
public partial class ControlPanel
{
    List<LibraryGame>? _games = Sample?.Games;
    HashSet<string> _runningGames = new();
    bool _scanning;
    TextBox? _libSearch;
    WrapPanel? _libGrid;
    TextBlock? _libStatus;
    readonly Dictionary<string, ImageSource?> _libArt = new();

    void BuildLibrary(bool rescan = false)
    {
        LibraryPage.Children.Clear();
        _libArt.Clear();

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var add = new Button { Style = (Style)FindResource("Btn"), Content = Tr("＋ ضيف لعبة"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
        add.Click += (_, _) => AddGameByHand();
        var refresh = new Button { Style = (Style)FindResource("Btn"), Content = Tr("حدّث"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
        refresh.Click += (_, _) => BuildLibrary(true);
        DockPanel.SetDock(refresh, Dock.Right); DockPanel.SetDock(add, Dock.Right);
        bar.Children.Add(refresh); bar.Children.Add(add);

        var sorts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0) };
        foreach (var (id, name) in new[] { ("recent", Tr("آخر وحدة لعبتها")), ("hours", Tr("الأكتر لعب")), ("name", Tr("الاسم")) })
        {
            var sid = id;
            var rb = SegButton(name, "libsort", S.LibrarySort == sid, () => { S.LibrarySort = sid; S.Save(); FillLibrary(); });
            sorts.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2, 0, 2, 0), Child = rb, MinWidth = 110 });
        }
        DockPanel.SetDock(sorts, Dock.Right);
        bar.Children.Add(sorts);
        _libSearch = new TextBox { ToolTip = Tr("دوّر على لعبة") };
        var hint = new TextBlock { Text = "🔍", Style = (Style)FindResource("DimText"), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 11, 0) };
        _libSearch.TextChanged += (_, _) => { hint.Visibility = _libSearch.Text == "" ? Visibility.Visible : Visibility.Collapsed; FillLibrary(); };
        bar.Children.Add(new Grid { Children = { _libSearch, hint } });
        LibraryPage.Children.Add(bar);

        _libStatus = new TextBlock { Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
        LibraryPage.Children.Add(_libStatus);
        _libGrid = new WrapPanel();
        LibraryPage.Children.Add(_libGrid);

        if (_games != null && !rescan) { FillLibrary(); return; }
        _libStatus.Text = Tr("عم دوّر على الألعاب…");
        ScanGames();
    }

    DateTime _scannedAt;
    bool _scanAgain;

    /// <summary>Looks for the games again, and shows them on whichever page is open.</summary>
    void ScanGames()
    {
        if (_scanning) { _scanAgain = true; return; }
        _scanning = true;
        _scanAgain = false;
        var play = _host.Play;
        Task.Run(() =>
        {
            var g = GameLibrary.Scan(S, play);
            var on = GameLibrary.Running(g);
            return (g, on);
        }).ContinueWith(t => Dispatcher.Invoke(() =>
        {
            _scanning = false;
            _scannedAt = DateTime.UtcNow;
            if (t.IsCompletedSuccessfully) { _games = t.Result.g; _runningGames = t.Result.on; }
            else _games ??= new();
            FillLibrary();
            FillHomeGame();
            if (_scanAgain) ScanGames();
        }));
    }

    void FillLibrary()
    {
        if (_libGrid == null || _games == null || _libStatus == null) return;
        _libGrid.Children.Clear();
        string q = _libSearch?.Text.Trim() ?? "";
        IEnumerable<LibraryGame> list = _games.Where(g => q == "" || g.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        list = S.LibrarySort switch
        {
            "name" => list.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
            "hours" => list.OrderByDescending(g => g.Minutes).ThenByDescending(g => g.LastPlayed),
            _ => list.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).ThenBy(g => g.Name),
        };
        var shown = list.ToList();
        var stores = _games.GroupBy(g => g.Source).Select(gr => $"{Tr(gr.Key)} {gr.Count()}");
        string hidden = S.LibraryHidden.Count > 0 ? Tf($" · {S.LibraryHidden.Count} مخفية") : "";
        _libStatus.Text = _games.Count == 0
            ? Tr("ما لقيت ألعاب. ضيف وحدة بإيدك من «ضيف لعبة».")
            : Tf($"{_games.Count} لعبة ({string.Join(Tr("، "), stores)}){hidden}. كبسة وحدة بتشغّلها، وكليك يمين لخيارات تانية. اللانشر بيفتح لحاله وقت اللعبة بتحتاجه، فما في داعي يشتغل مع ويندوز.");
        foreach (var g in shown) _libGrid.Children.Add(GameCard(g));
        if (S.LibraryHidden.Count > 0)
        {
            var unhide = new Button { Style = (Style)FindResource("Btn"), Content = Tf($"رجّع المخفيات ({S.LibraryHidden.Count})"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            unhide.Click += (_, _) => { S.LibraryHidden.Clear(); S.Save(); BuildLibrary(true); };
            _libGrid.Children.Add(new Border { Width = 2000, Child = unhide });
        }
    }

    FrameworkElement GameCard(LibraryGame g)
    {
        const double W = 150, H = 225;
        var art = new Grid { Width = W, Height = H, ClipToBounds = true };
        art.Clip = new RectangleGeometry(new Rect(0, 0, W, H), 12, 12);
        var cover = LoadArt(g.Cover, 300);
        if (cover != null)
            art.Children.Add(new Image { Source = cover, Stretch = Stretch.UniformToFill });
        else
        {
            // No store art: the game's icon on a colour made from its name.
            int h = Math.Abs(g.Name.GetHashCode());
            var c1 = Color.FromRgb((byte)(40 + h % 60), (byte)(30 + h / 7 % 50), (byte)(60 + h / 13 % 80));
            art.Children.Add(new Border { Background = new LinearGradientBrush(c1, Color.FromRgb(16, 17, 21), 90) });
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10) };
            var icon = LoadIcon(g.Icon ?? g.Exe);
            if (icon != null) stack.Children.Add(new Image { Source = icon, Width = 56, Height = 56, Margin = new Thickness(0, 0, 0, 12) });
            stack.Children.Add(new TextBlock { Text = g.Name, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            art.Children.Add(stack);
        }
        bool running = _runningGames.Contains(g.Key);
        if (running || g.Missing)
            art.Children.Add(new Border
            {
                Background = OverlayWindow.B(running ? "#E022C55E" : "#E0374151"), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 3),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8),
                Child = new TextBlock { Text = running ? Tr("شغّالة") : Tr("القرص مو موصول"), FontSize = 11, Foreground = Brushes.White },
            });
        var hover = new Border { Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), Opacity = 0 };
        hover.Child = new Border
        {
            Width = 54, Height = 54, CornerRadius = new CornerRadius(27), Background = (Brush)FindResource("Accent"),
            Child = new TextBlock { Text = "\uE768", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 22, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) },
        };
        art.Children.Add(hover);

        var info = new StackPanel { Margin = new Thickness(2, 8, 2, 0), Width = W };
        // In its own direction, so that a long name loses its end and not its beginning.
        var way = UiExt.DirectionOf(g.Name);
        info.Children.Add(new TextBlock { Text = g.Name, FontWeight = FontWeights.SemiBold, FlowDirection = way, TextAlignment = way == Dir ? TextAlignment.Left : TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = g.Name });
        string meta = Tr(g.Source) + (Lang.Rtl ? "\u200F" : "");
        if (g.Minutes >= 1) meta += " · " + (g.Minutes >= 60 ? Tf($"{g.Minutes / 60:0.#} ساعة") : Tf($"{g.Minutes:0} د"));
        else if (g.LastPlayed != null) meta += " · " + Ago(g.LastPlayed.Value);
        info.Children.Add(new TextBlock { Text = meta, Style = (Style)FindResource("DimText"), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis });

        var card = new StackPanel { Margin = new Thickness(0, 0, 14, 18), Cursor = Cursors.Hand, Opacity = g.Missing ? 0.55 : 1, ToolTip = g.Dir };
        card.Children.Add(art);
        card.Children.Add(info);
        card.MouseEnter += (_, _) => hover.Opacity = 1;
        card.MouseLeave += (_, _) => hover.Opacity = 0;
        card.MouseLeftButtonUp += (_, _) => PlayGame(g);

        var menu = new ContextMenu { FlowDirection = Dir };
        void Item(string text, Action a) { var mi = new MenuItem { Header = text }; mi.Click += (_, _) => a(); menu.Items.Add(mi); }
        Item(Tr("شغّل"), () => PlayGame(g));
        Item(Tr("افتح المجلد"), () => GameLibrary.OpenFolder(g));
        PictureItems(menu, g);
        if (g.Source == "يدوي") Item(Tr("شيلها من المكتبة"), () => { S.LibraryExtra.Remove(g.Id); S.Save(); BuildLibrary(true); });
        else Item(Tr("خبّيها من المكتبة"), () => { S.LibraryHidden.Add(g.Key); S.Save(); BuildLibrary(true); });
        card.ContextMenu = menu;
        return card;
    }

    /// <summary>Another picture for a game, and back to the store's.</summary>
    void PictureItems(ContextMenu menu, LibraryGame g)
    {
        var pick = new MenuItem { Header = Tr("غيّر صورتها…") };
        pick.Click += (_, _) => PickPicture(g);
        menu.Items.Add(pick);
        if (!S.GamePictures.ContainsKey(g.Key)) return;
        var back = new MenuItem { Header = Tr("رجّع صورتها الأصلية") };
        back.Click += (_, _) => { S.GamePictures.Remove(g.Key); S.Save(); ScanGames(); };
        menu.Items.Add(back);
    }

    void PickPicture(LibraryGame g)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Tr("صورة") + "|*.jpg;*.jpeg;*.png;*.bmp;*.webp", Title = Tf($"اختار صورة لـ «{g.Name}»") };
        if (dlg.ShowDialog(this) != true) return;
        S.GamePictures[g.Key] = dlg.FileName;
        S.Save();
        ScanGames();
    }

    void PlayGame(LibraryGame g)
    {
        if (g.Missing) { if (_libStatus != null) _libStatus.Text = Tf($"«{g.Name}» على قرص مو موصول هلق."); return; }
        try
        {
            GameLibrary.Launch(g);
            if (_libStatus != null) _libStatus.Text = Tf($"▶ عم تفتح «{g.Name}»…") + (g.Source is "Steam" or "Epic" or "Ubisoft" ? Tf($" (إذا {g.Source} مسكّر رح يفتح أول)") : "");
        }
        catch (Exception ex) { if (_libStatus != null) _libStatus.Text = Tr("ما زبط التشغيل: ") + ex.Message; }
    }

    void AddGameByHand()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Tr("لعبة (*.exe)|*.exe"), Title = Tr("اختار ملف تشغيل اللعبة") };
        if (dlg.ShowDialog(this) != true) return;
        if (!S.LibraryExtra.Contains(dlg.FileName, StringComparer.OrdinalIgnoreCase)) S.LibraryExtra.Add(dlg.FileName);
        S.Save();
        BuildLibrary(true);
    }

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalDays >= 365 ? Tf($"من {(int)(d.TotalDays / 365)} سنة") : d.TotalDays >= 30 ? Tf($"من {(int)(d.TotalDays / 30)} شهر")
             : d.TotalDays >= 1 ? Tf($"من {(int)d.TotalDays} يوم") : d.TotalHours >= 1 ? Tf($"من {(int)d.TotalHours} ساعة") : Tr("هلق");
    }

    ImageSource? LoadArt(string? file, int width)
    {
        if (file == null) return null;
        string key = width + "|" + file;
        if (_libArt.TryGetValue(key, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.UriSource = new Uri(file);
            b.DecodePixelWidth = width;
            b.CacheOption = BitmapCacheOption.OnLoad; // don't keep Steam's file open
            b.EndInit();
            b.Freeze();
            img = b;
        }
        catch { }
        if (img != null) _libArt[key] = img; // Steam may still be fetching it: another try next time
        return img;
    }

    ImageSource? LoadIcon(string? exe)
    {
        if (exe == null || !File.Exists(exe)) return null;
        if (_libArt.TryGetValue("icon:" + exe, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            if (exe.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) img = LoadArt(exe, 64);
            else
            {
                using var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                if (ico != null)
                {
                    var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    img = src;
                }
            }
        }
        catch { }
        return _libArt["icon:" + exe] = img;
    }
}
