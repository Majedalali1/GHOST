using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameHUD;

/// <summary>Look → live wallpapers: the list, where each one goes, and when they stop.</summary>
public partial class ControlPanel
{
    static string? _wallSel;          // the one being edited
    string _wallScreen = "";          // the screen being set (when every screen has its own)
    static string _wallSaid = "";
    bool _wallBusy, _wallScanned, _wallAddRule;
    CancellationTokenSource? _wallStop;
    (List<WallPick> Videos, List<WallPick> Drawn)? _engine;
    readonly HashSet<string> _enginePicked = new(); // the ones to be turned into videos
    TextBlock? _wallNow, _wallNote, _wallNumbers;
    Button? _wallPause, _wallAnyway;

    Wallpapers Walls => _host.Walls;
    WallSettings Wl => _host.Walls.W;
    string WallKey => Wl.Layout == "each" ? _wallScreen : "*";
    WallItem? WallNow => Wl.On_(WallKey);

    void WallSave() { S.Save(); Walls.Apply(); }

    void BuildWall()
    {
        bool was = _loading;
        _loading = true;
        double scroll = PageScroll.VerticalOffset;
        WallPage.Children.Clear();
        var screens = Wallpapers.Screens();
        if (screens.All(s => s.Id != _wallScreen)) _wallScreen = screens.FirstOrDefault()?.Id ?? "";
        if (Wl.Find(_wallSel) == null) _wallSel = WallNow?.Id;

        WallPage.Children.Add(Card(WallStatus()));
        WallPage.Children.Add(Card(WallList(screens)));
        WallPage.Children.Add(Card(WallScenes(screens)));
        WallPage.Children.Add(Card(WallLive(screens)));
        if (Wl.Find(_wallSel) is { } item) WallPage.Children.Add(Card(WallEditor(item)));
        if (Wl.Items.Count > 0)
        {
            WallPage.Children.Add(Card(WallWhen(screens.Count > 1)));
            WallPage.Children.Add(Card(WallSoundCard()));
            if (Wl.Items.Count > 1) WallPage.Children.Add(Card(WallTurns()));
        }
        WallPage.Children.Add(Card(WallSpeed()));
        _loading = was;
        UpdateWall();
        PageScroll.UpdateLayout();
        PageScroll.ScrollToVerticalOffset(scroll);
        if (!_wallScanned && !Walls.Quiet) { _wallScanned = true; _ = WallFirstLook(); }
    }

    async Task WallFirstLook()
    {
        try
        {
            bool cards = Wl.Cards.Count == 0;
            if (cards) await Walls.ReadCards();
            int n = await Walls.Rescan();
            if (n > 0) _wallSaid = n == 1 ? Tr("انضافت خلفية جديدة من مجلداتك.") : Tf($"انضاف {n} خلفيات جديدة من مجلداتك.");
            if ((cards || n > 0) && NavWall.IsChecked == true) BuildWall();
        }
        catch (Exception ex) { App.Note(ex); }
    }

    // ---------- small pieces ----------

    FrameworkElement WallSegs<T>(string group, IEnumerable<(T Value, string Text)> options, T now, Action<T> set, bool wide = false)
    {
        var list = options.ToList();
        Panel p = wide ? new WrapPanel() : new UniformGrid { Rows = 1 };
        foreach (var (value, text) in list)
            p.Children.Add(SegButton(text, group, EqualityComparer<T>.Default.Equals(value, now), () => { if (!_loading) set(value); }));
        return new Border { Style = (Style)FindResource("SegGroup"), Child = p, HorizontalAlignment = HorizontalAlignment.Left };
    }

    TextBlock WallDim(string text, double top = 0, double bottom = 0) => new() { Text = text, Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, bottom) };

    CheckBox WallSwitch(string text, string? hint, bool on, Action<bool> set, double top = 12)
    {
        object content = text;
        if (hint != null)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(WallDim(hint));
            content = sp;
        }
        var c = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on, Content = content, Margin = new Thickness(0, top, 0, 0) };
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }

    Button WallButton(string text, Action click, string style = "Btn", bool enabled = true)
    {
        var b = new Button { Style = (Style)FindResource(style), Content = text, Margin = new Thickness(0, 0, 8, 8), IsEnabled = enabled };
        b.Click += (_, _) => click();
        return b;
    }

    static string Fps(double f) => f <= 0 ? Tr("صورة ثابتة") : Tf($"{Math.Round(f, f % 1 is > 0.02 and < 0.98 ? 2 : 0)} إطار");

    static string SizeName(WallItem i) => Math.Max(i.W, i.H) switch { >= 7600 => "8K", >= 5000 => "5K", >= 3800 => "4K", >= 2500 => "2K", >= 1900 => "1080p", >= 1200 => "720p", _ => Dims(i.W, i.H) };

    /// <summary>Width first, also in the middle of Arabic.</summary>
    static string Dims(int w, int h) => $"{w}\u200E×\u200E{h}";

    BitmapImage? WallPicture(string file, int width)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            b.DecodePixelWidth = width;
            b.UriSource = new Uri(file);
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception) { return null; }
    }

    /// <summary>A picture with rounded corners, a name under it and small print.</summary>
    Border WallTile(BitmapImage? picture, string name, string small, bool on, string? corner, Action click, ContextMenu? bin = null)
    {
        var top = new Grid { Height = 98 };
        top.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8), Background = picture == null ? (Brush)FindResource("Hover") : new ImageBrush(picture) { Stretch = Stretch.UniformToFill },
            Child = picture == null ? new TextBlock { Text = "\uE8B9", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 26, Foreground = (Brush)FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null,
        });
        if (corner != null)
            top.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xB8, 0, 0, 0)), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                Child = new TextBlock { Text = corner, Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold },
            });
        Button? drop = null;
        if (bin != null)
        {
            drop = new Button { Style = (Style)FindResource("Btn"), Content = new TextBlock { Text = "\uE74D", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 13 }, ToolTip = Tr("احذف"), Padding = new Thickness(7, 5, 7, 5), Margin = new Thickness(5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Opacity = 0 };
            drop.Click += (_, _) => { bin.PlacementTarget = drop; bin.Placement = PlacementMode.Bottom; bin.IsOpen = true; };
            top.Children.Add(drop);
        }
        var sp = new StackPanel();
        sp.Children.Add(top);
        sp.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 7, 4, 0), ToolTip = name });
        sp.Children.Add(new TextBlock { Text = small, Style = (Style)FindResource("DimText"), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 1, 4, 4) });
        var tile = new Border
        {
            Width = 181, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(5), CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand, Child = sp,
            Background = (Brush)FindResource("Card2"), BorderThickness = new Thickness(2), BorderBrush = on ? (Brush)FindResource("Accent") : Brushes.Transparent, ContextMenu = bin,
        };
        tile.MouseEnter += (_, _) => { tile.Background = (Brush)FindResource("Hover"); if (drop != null) drop.Opacity = 1; };
        tile.MouseLeave += (_, _) => { tile.Background = (Brush)FindResource("Card2"); if (drop != null) drop.Opacity = 0; };
        tile.MouseLeftButtonUp += (_, _) => click();
        return tile;
    }

    // ---------- on, off, and what it's doing ----------

    UIElement WallStatus()
    {
        var box = new StackPanel();
        box.Children.Add(WallSwitch(Tr("خلفية متحركة على سطح المكتب"), null, Wl.On, on =>
        {
            Wl.On = on;
            if (on) Wl.Paused = false;
            WallSave();
            BuildWall();
        }, 0));
        _wallNow = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), FontWeight = FontWeights.SemiBold };
        _wallNumbers = WallDim("", 3);
        box.Children.Add(_wallNow);
        box.Children.Add(_wallNumbers);
        var row = new WrapPanel { Margin = new Thickness(0, 12, 0, -8) };
        _wallPause = WallButton("", () => { Wl.Paused = !Wl.Paused; WallSave(); UpdateWall(); }, "Primary");
        row.Children.Add(_wallPause);
        if (Wl.Items.Count > 1) row.Children.Add(WallButton(Tr("التالي"), () => { if (Walls.Turn(true)) { Walls.Apply(); _wallSel = WallNow?.Id; BuildWall(); } }));
        _wallAnyway = WallButton(Tr("شغّلها مع اللعبة"), () => Walls.ShowAnyway());
        row.Children.Add(_wallAnyway);
        if (Wl.On && Wl.Items.Count > 0) box.Children.Add(row);
        _wallNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Foreground = (Brush)FindResource("Warn"), Visibility = Visibility.Collapsed };
        box.Children.Add(_wallNote);
        return box;
    }

    int _wallTicks;

    /// <summary>The live lines, once a second while the page is open.</summary>
    void UpdateWall()
    {
        LivePlay();
        if (_wallNow == null || NavWall.IsChecked != true) return;
        var state = Walls.State;
        if (!Wl.On) (_wallNow.Text, _wallNumbers!.Text) = (Tr("مطفية"), Tr("ما في شي شغّال بالخلفية."));
        else if (Wl.Items.Count == 0) (_wallNow.Text, _wallNumbers!.Text) = (Tr("ما في خلفيات بعد"), Tr("استورد فيديو أو صورة من تحت."));
        else
        {
            string why = Walls.Why, name = WallNow?.Name ?? "";
            bool playing = state.Any(s => !s.Paused && s.Error == null);
            _wallNow.Text = playing ? Tr("شغّالة: ") + name : state.FirstOrDefault(s => s.Error != null) is { } bad ? Tr("ما اشتغلت: ") + bad.Error : why != "" ? Tr("موقفة: ") + why : Tr("عم تشتغل…");
            _wallNumbers!.Text = playing
                ? string.Join("\n", state.Where(s => !s.Paused && s.Error == null).Select(s => s.Want <= 0 ? Tr("صورة ثابتة، ما بتاخد شي من الكرت.") : Tf($"عم تعرض {s.Shown:0} إطار من {s.Want:0} بالثانية") + (s.Card ? Tr("، والفك عالكرت.") : Tr("، والفك عالمعالج لأن الكرت ما بيدعم هالنوع.")) + (Walls.Slow(s.Id) ? Tr(" الكرت مو ملحّق.") : "")))
                : Walls.HeldByGame ? Tr("بترجع لحالها لما تسكّر اللعبة.") : why != "" ? Tr("بترجع لحالها.") : "";
        }
        if (_wallPause != null) { _wallPause.Content = Wl.Paused ? Tr("كمّل") : Tr("وقّفها مؤقتاً"); }
        if (_wallAnyway != null) _wallAnyway.Visibility = Walls.HeldByGame ? Visibility.Visible : Visibility.Collapsed;
        if (_wallNote != null && _wallTicks++ % 5 == 0)
        {
            string note = Wl.On && !Walls.Quiet && !_wallBusy && Wallpapers.EngineRunning() ? Tr("Wallpaper Engine شغّال كمان. الاثنين سوا بياخدوا من الكرت مرتين، وبتشوف واحد منهم بس: سكّر اللي ما بدك ياه.") : "";
            _wallNote.Text = note;
            _wallNote.Visibility = note == "" ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    // ---------- the list ----------

    UIElement WallList(List<WallView> screens)
    {
        var box = new StackPanel();
        box.Children.Add(H2(Tr("خلفياتك")));

        if (screens.Count > 1)
        {
            box.Children.Add(WallSegs("walllay", new[] { ("same", Tr("نفسها على كل الشاشات")), ("each", Tr("كل شاشة لحالها")), ("span", Tr("وحدة ممدودة على الكل")) }, Wl.Layout, v => { Wl.Layout = v; WallSave(); BuildWall(); }));
            if (Wl.Layout == "each")
            {
                var pick = WallSegs("wallscr", screens.Select((s, i) => (s.Id, Tf($"شاشة {i + 1}{(s.Main ? Tr(" (الأساسية)") : "")}  {Dims(s.Rect.Width, s.Rect.Height)}"))), _wallScreen, v => { _wallScreen = v; _wallSel = WallNow?.Id; BuildWall(); }, true);
                pick.Margin = new Thickness(0, 8, 0, 0);
                box.Children.Add(pick);
            }
        }

        var row = new WrapPanel { Margin = new Thickness(0, screens.Count > 1 ? 14 : 0, 0, 4) };
        bool free = !_wallBusy;
        row.Children.Add(WallButton(Tr("استورد ملفات"), () => _ = WallFilesPick(), "Primary", free));
        row.Children.Add(WallButton(Tr("اربط مجلد"), () => _ = WallFolderPick(), "Btn", free));
        row.Children.Add(WallButton(Tr("من Wallpaper Engine"), () => _ = WallEngine(), "Btn", free));
        row.Children.Add(WallButton(Tr("الصق ملفات أو رابط"), () => _ = WallPaste(), "Btn", free));
        if (_wallBusy && _wallStop != null && _sceneNow == null) row.Children.Add(WallButton(Tr("إلغاء"), () => _wallStop?.Cancel()));
        box.Children.Add(row);
        box.Children.Add(WallDim(Tr("أو اسحب الملفات وارميها هون. بتزبط فيديوهات mp4 وwebm وmkv وmov وavi وwmv، وGIF، والصور. الملف بيضل مكانه وما بينتسخ."), 0, 12));
        var said = new TextBlock { Text = _wallSaid, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12), Visibility = _wallSaid == "" ? Visibility.Collapsed : Visibility.Visible };
        _wallSayBox = said;
        box.Children.Add(said);

        if (_engine is { } e) box.Children.Add(WallEngineList(e));

        var tiles = new WrapPanel();
        string? now = WallNow?.Id;
        foreach (var i in Wl.Items)
        {
            bool gone = !File.Exists(i.File);
            tiles.Children.Add(WallTile(WallPicture(Wallpapers.Thumb(i), 300), Scenes.Shown(i.Name), gone ? Tr("الملف مو موجود") : $"{Fps(i.Fps)}{(i.Fps > 0 ? " · " + i.Codec : "")}{(i.Sound ? Tr(" · صوت") : "")}", i.Id == now, SizeName(i) + (i.Hdr ? " HDR" : ""), () =>
            {
                _wallSel = i.Id;
                if (!gone)
                {
                    Wl.Screens[WallKey] = i.Id;
                    Wl.On = true;
                    WallSave();
                }
                BuildWall();
            }, WallBin(i)));
        }
        box.Children.Add(tiles);

        if (Wl.Folders.Count > 0)
        {
            box.Children.Add(WallDim(Tr("المجلدات المربوطة (أي ملف جديد فيها بينضاف لحاله):"), 6, 4));
            foreach (var f in Wl.Folders.ToList())
            {
                var line = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var off = WallButton(Tr("فك الربط"), () => { Wl.Folders.Remove(f); S.Save(); BuildWall(); });
                off.Margin = new Thickness(0); off.Padding = new Thickness(10, 3, 10, 3);
                DockPanel.SetDock(off, Dock.Right);
                line.Children.Add(off);
                line.Children.Add(new TextBlock { Text = f, FlowDirection = FlowDirection.LeftToRight, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left });
                box.Children.Add(line);
            }
        }
        return box;
    }

    /// <summary>What can be done with one that isn't wanted any more.</summary>
    ContextMenu WallBin(WallItem i)
    {
        var menu = new ContextMenu { FlowDirection = Dir };
        void Item(string text, Action a) { var m = new MenuItem { Header = text, IsEnabled = !_wallBusy }; m.Click += (_, _) => a(); menu.Items.Add(m); }
        if (Wallpapers.CanDelete(i)) Item(Tr("احذفها مع ملفها (عسلة المحذوفات)"), () => _ = WallDelete(i));
        Item(Tr("شيلها من القائمة بس"), () => WallForget(i));
        return menu;
    }

    void WallForget(WallItem i) { Walls.Remove(i); if (_wallSel == i.Id) _wallSel = null; WallSay(""); BuildWall(); }

    async Task WallDelete(WallItem i)
    {
        if (_wallBusy) return;
        _wallBusy = true;
        string name = Scenes.Shown(i.Name);
        WallSay(Tf($"عم احذف «{name}»…"));
        try { _wallSaid = await Walls.Delete(i) is { } error ? Tf($"انشالت من القائمة، بس الملف ما انحذف: {error}") : Tf($"✓ «{name}» راحت عسلة المحذوفات. إذا غيّرت رأيك، رجّعها من السلة."); }
        catch (Exception ex) { _wallSaid = Tr("ما زبط: ") + ex.Message; }
        finally { _wallBusy = false; }
        if (_wallSel == i.Id) _wallSel = null;
        if (NavWall.IsChecked == true) BuildWall();
    }

    TextBlock? _wallSayBox;
    void WallSay(string text)
    {
        _wallSaid = text;
        if (_wallSayBox != null) { _wallSayBox.Text = text; _wallSayBox.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible; }
    }

    async Task WallImport(IReadOnlyList<(string, string?)> files, string nothing)
    {
        if (_wallBusy) return;
        if (files.Count == 0) { WallSay(nothing); return; }
        _wallBusy = true;
        try
        {
            var (added, bad, had) = await Walls.Import(files, (n, of) => WallSay(Tf($"عم اقرا {n} من {of}…")));
            var t = new StringBuilder();
            if (added.Count > 0) t.Append(added.Count == 1 ? Tf($"انضافت «{Scenes.Shown(added[0].Name)}». كبسة عليها بتحطها.") : Tf($"انضاف {added.Count}. كبسة على أي وحدة بتحطها."));
            if (had > 0) t.Append(t.Length > 0 ? " " : "").Append(added.Count == 0 && bad.Count == 0 ? Tr("موجودة عندك من قبل.") : Tf($"{had} كانوا موجودين."));
            foreach (var b in bad.Take(4)) t.Append(t.Length > 0 ? "\n" : "").Append(b);
            if (bad.Count > 4) t.Append(Tf($"\nو{bad.Count - 4} غيرهم ما انقروا."));
            _wallSaid = t.ToString();
            if (added.Count > 0) _wallSel = added[0].Id;
        }
        catch (Exception ex) { _wallSaid = Tr("ما زبط: ") + ex.Message; }
        finally { _wallBusy = false; }
        if (NavWall.IsChecked == true) BuildWall();
    }

    Task WallFilesPick()
    {
        string Star(string[] ext) => string.Join(";", ext.Select(x => "*" + x));
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Tr("اختار الخلفيات"), Multiselect = true, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Filter = Tf($"فيديوهات وصور|{Star(WallFiles.Videos)};*.gif;{Star(WallFiles.Pictures)}|كل الملفات|*.*"),
        };
        return dlg.ShowDialog(this) == true ? WallImport(dlg.FileNames.Select(f => (f, (string?)null)).ToList(), "") : Task.CompletedTask;
    }

    async Task WallFolderPick()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Tr("اختار مجلد الخلفيات"), InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) };
        if (dlg.ShowDialog(this) != true) return;
        string dir = dlg.FolderName;
        WallSay(Tr("عم دوّر بالمجلد…"));
        var files = await Task.Run(() => Wallpapers.Expand(new[] { dir }));
        if (!Wl.Folders.Contains(dir, StringComparer.OrdinalIgnoreCase)) Wl.Folders.Add(dir);
        S.Save();
        await WallImport(files.Select(f => (f, (string?)null)).ToList(), Tr("المجلد انربط، بس ما فيه فيديوهات ولا صور هلق."));
    }

    async Task WallPaste()
    {
        List<string> files = new();
        string text = "";
        try
        {
            if (Clipboard.ContainsFileDropList()) files = Clipboard.GetFileDropList().Cast<string>().ToList();
            else if (Clipboard.ContainsText()) text = Clipboard.GetText().Trim().Trim('"');
        }
        catch (COMException) { WallSay(Tr("الحافظة مشغولة، جرّب مرة تانية.")); return; }
        if (files.Count == 0 && text != "" && !text.Contains('\n') && (File.Exists(text) || Directory.Exists(text))) files.Add(text);
        if (files.Count > 0) { await WallImport((await Task.Run(() => Wallpapers.Expand(files))).Select(f => (f, (string?)null)).ToList(), Tr("ما لقيت فيديو ولا صورة بيلي نسخته.")); return; }
        if (!text.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { WallSay(Tr("انسخ ملفات من المستكشف، أو رابط مباشر لفيديو، وبعدها اكبس هون.")); return; }

        if (_wallBusy) return;
        _wallBusy = true;
        _wallStop = new();
        _wallSaid = Tr("عم نزّل…");
        BuildWall();
        string? file = null;
        try { file = await Wallpapers.Fetch(text, p => Dispatcher.BeginInvoke(() => WallSay(Tf($"عم نزّل… {p * 100:0}%"))), _wallStop.Token); }
        catch (OperationCanceledException) { _wallSaid = Tr("وقف التنزيل."); }
        catch (Exception ex) { _wallSaid = Tr("ما زبط: ") + ex.Message; }
        _wallBusy = false;
        _wallStop = null;
        if (file != null) await WallImport(new[] { (file, (string?)null) }, "");
        else if (NavWall.IsChecked == true) BuildWall();
    }

    // Wallpaper Engine

    async Task WallEngine()
    {
        if (_engine != null) { _engine = null; BuildWall(); return; }
        WallSay(Tr("عم دوّر على خلفيات Wallpaper Engine…"));
        var found = await Task.Run(Wallpapers.FromEngine);
        if (found.Videos.Count + found.Drawn.Count == 0) { WallSay(Tr("ما لقيت Wallpaper Engine على هالجهاز.")); return; }
        _wallSaid = "";
        _enginePicked.Clear();
        _engine = found;
        BuildWall();
    }

    UIElement WallEngineList((List<WallPick> Videos, List<WallPick> Drawn) e)
    {
        var fresh = e.Videos.Where(v => Wl.Items.All(i => !i.File.Equals(v.File, StringComparison.OrdinalIgnoreCase))).ToList();
        var box = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (fresh.Count > 0) buttons.Children.Add(WallButton(Tf($"ضيف الكل ({fresh.Count})"), () => _ = WallImport(fresh.Select(v => (v.File, (string?)v.Name)).ToList(), ""), "Primary", !_wallBusy));
        buttons.Children.Add(WallButton(Tr("سكّر"), () => { _engine = null; BuildWall(); }));
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        head.Children.Add(WallDim(fresh.Count == 0 ? Tr("كل فيديوهاتك من Wallpaper Engine صارت هون.") : Tr("الفيديوهات: كبسة على أي وحدة بتضيفها. بتنقرا من مكانها.")));
        box.Children.Add(head);
        var tiles = new WrapPanel();
        foreach (var v in fresh)
        {
            var tile = WallTile(WallPicture(Walls.PreviewFile(v), 300), v.Name, Path.GetExtension(v.File).TrimStart('.').ToUpperInvariant(), false, null, () => _ = WallImport(new[] { (v.File, (string?)v.Name) }, ""));
            tiles.Children.Add(tile);
        }
        if (fresh.Count > 0) box.Children.Add(new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = tiles });
        var drawn = e.Drawn.Where(d => Wl.Items.All(i => i.Made != "engine|" + d.File || !File.Exists(i.File))).ToList();
        if (drawn.Count > 0) WallDrawn(box, drawn);
        var seen = fresh.Concat(drawn).ToList();
        if (!Walls.Quiet && seen.Any(v => v.Preview != null && !File.Exists(Walls.PreviewFile(v)))) _ = WallPreviews(seen);
        return new Border { Background = (Brush)FindResource("Card"), BorderBrush = (Brush)FindResource("Stroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 14), Child = box };
    }

    /// <summary>For page pictures: the list open, a few picked.</summary>
    public async Task EngineDemo()
    {
        var found = Wallpapers.FromEngine();
        found = (found.Videos.Take(4).ToList(), found.Drawn.Take(18).ToList());
        await Walls.MakePreviews(found.Videos.Concat(found.Drawn).ToList());
        _engine = found;
        foreach (var d in found.Drawn.Take(3)) _enginePicked.Add(d.File);
    }

    /// <summary>Its scenes and web pages: picked here, then each is filmed into a video.</summary>
    void WallDrawn(Panel box, List<WallPick> drawn)
    {
        _enginePicked.IntersectWith(drawn.Select(d => d.File));
        box.Children.Add(new TextBlock { Text = Tf($"مو فيديو ({drawn.Count})"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 2) });
        box.Children.Add(WallDim(Tr("هدول Wallpaper Engine بيرسمهن لحظة بلحظة. اختار اللي بدك ياهن، والبرنامج بيصوّر كل وحدة 32 ثانية وبيعملها فيديو بيعيد حاله، مع صوتها إذا فيها. بعدها ما بتحتاج Wallpaper Engine. اللي بيتحرك مع الماوس أو مع الموسيقى بيوقف عن هالشي، والساعة بتضل على وقت التصوير."), 0, 8));
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
        var all = new List<(WallPick Pick, Border Tile)>();
        var go = WallButton("", () => _ = WallFilm(drawn.Where(d => _enginePicked.Contains(d.File)).ToList()), "Primary");
        Button every = null!;
        every = WallButton("", () =>
        {
            bool none = _enginePicked.Count == drawn.Count;
            foreach (var d in drawn) if (none) _enginePicked.Remove(d.File); else _enginePicked.Add(d.File);
            Show();
        }, enabled: !_wallBusy);
        void Show()
        {
            int n = _enginePicked.Count;
            go.Content = n == 0 ? Tr("حوّل المختارة") : Tf($"حوّل المختارة ({n}) · تقريباً {Math.Max(1, Math.Round(n * 45 / 60.0)):0} دقيقة · {n * 0.07:0.0} غيغا");
            go.IsEnabled = n > 0 && !_wallBusy;
            every.Content = n == drawn.Count ? Tr("شيل الاختيار") : Tr("اختار الكل");
            foreach (var (pick, tile) in all) tile.BorderBrush = _enginePicked.Contains(pick.File) ? (Brush)FindResource("Accent") : Brushes.Transparent;
        }
        row.Children.Add(go);
        row.Children.Add(every);
        box.Children.Add(row);
        var tiles = new WrapPanel();
        foreach (var d in drawn)
        {
            var tile = WallTile(WallPicture(Walls.PreviewFile(d), 300), d.Name, "Scene", false, null, () => { if (_wallBusy) return; if (!_enginePicked.Remove(d.File)) _enginePicked.Add(d.File); Show(); });
            all.Add((d, tile));
            tiles.Children.Add(tile);
        }
        Show();
        box.Children.Add(new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = tiles });
    }

    async Task WallFilm(List<WallPick> picks)
    {
        if (_wallBusy || picks.Count == 0) return;
        _wallBusy = true;
        _wallStop = new();
        var stop = _wallStop.Token;
        _wallSaid = Tr("عم افتح Wallpaper Engine…");
        BuildWall();
        int done = 0;
        var bad = new List<string>();
        WallItem? last = null;
        for (int n = 1; n <= picks.Count && !stop.IsCancellationRequested; n++)
        {
            var p = picks[n - 1];
            int now = n;
            string? error = null;
            try
            {
                (var item, error) = await Walls.Film(p, q => Dispatcher.BeginInvoke(() => { if (_wallBusy && !stop.IsCancellationRequested) WallSay(Tf($"عم حوّل «{p.Name}» ({now} من {picks.Count})… {q * 100:0}%")); }), stop);
                if (item != null) { done++; last = item; _enginePicked.Remove(p.File); }
            }
            catch (Exception ex) { error = ex.Message; }
            if (error != null && !stop.IsCancellationRequested) bad.Add($"{p.Name}: {error}");
            if (Walls.InGame) break;
        }
        var t = new StringBuilder();
        if (done > 0) t.Append(done == 1 ? Tf($"✓ «{last!.Name}» صارت عندك. كبسة عليها تحت بتحطها.") : Tf($"✓ صار عندك {done} جداد. كبسة على أي وحدة تحت بتحطها."));
        else if (bad.Count == 0) t.Append(Tr("انلغت."));
        foreach (var b in bad.Take(4)) t.Append(t.Length > 0 ? "\n" : "").Append(b);
        if (bad.Count > 4) t.Append(Tf($"\nو{bad.Count - 4} غيرهم ما زبطوا."));
        _wallSaid = t.ToString();
        if (last != null) _wallSel = last.Id;
        _wallBusy = false;
        _wallStop = null;
        if (NavWall.IsChecked == true) BuildWall();
    }

    // ---------- ready-made ones ----------

    static string _sceneKind = "", _sceneSaid = "";
    static bool _sceneForLive;    // what was said last belongs to the card for pictures
    static int _sceneLines, _sceneFps;
    string? _sceneNow;            // the one being made
    TextBlock? _sceneSay;
    ProgressBar? _sceneBar;

    static string LinesName(int h) => h switch { 720 => "720p", 1080 => "1080p", 1440 => "2K", _ => "4K" };

    UIElement WallScenes(List<WallView> screens)
    {
        var box = new StackPanel();
        box.Children.Add(H2(Tr("خلفيات جاهزة")));
        if (_sceneLines == 0)
        {
            // What the screen can show is what suits it.
            var main = screens.OrderByDescending(s => (long)s.Rect.Width * s.Rect.Height).FirstOrDefault();
            int lines = main == null ? 1080 : Math.Min(main.Rect.Width, main.Rect.Height);
            double hz = main?.Hz ?? 60;
            _sceneLines = Scenes.Heights.MinBy(h => Math.Abs(h - lines));
            _sceneFps = Scenes.Speeds.Where(f => f <= hz + 2).DefaultIfEmpty(60).Max();
        }
        var (w, h) = Wallpapers.SceneSize(_sceneLines, Wl.Layout, screens);

        box.Children.Add(WallSegs("wskind", new[] { ("", Tr("الكل")) }.Concat(Scenes.Kinds), _sceneKind, v => { _sceneKind = v; BuildWall(); }));
        var how = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        void Pick(string label, FrameworkElement segs)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 22, 8) };
            p.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            p.Children.Add(segs);
            how.Children.Add(p);
        }
        Pick(Tr("الدقة:"), WallSegs("wslines", Scenes.Heights.Select(x => (x, LinesName(x))), _sceneLines, v => { _sceneLines = v; BuildWall(); }));
        Pick(Tr("إطار بالثانية:"), WallSegs("wsfps", Scenes.Speeds.Select(x => (x, x.ToString())), _sceneFps, v => { _sceneFps = v; BuildWall(); }));
        box.Children.Add(how);
        box.Children.Add(WallDim(Tf($"اختار وحدة: البرنامج بيرسمها على كرتك مرة وحدة بمقاس {Dims(w, h)}، بيحفظها فيديو، وبيحطها لحاله. بعدها بتشتغل متل أي فيديو."), 0, 12));

        WallPlace(box);
        SceneProgress(box, !_sceneForLive);

        var tiles = new WrapPanel();
        string? now = WallNow?.Made;
        foreach (var s in Scenes.All.Where(s => _sceneKind == "" || s.Kind == _sceneKind))
        {
            var made = Walls.MadeBefore(s, w, h, _sceneFps);
            string size = Tf($"{Scenes.Size(s, w, h, _sceneFps) / 1e6:0} ميغا");
            var tile = WallTile(ScenePicture(s), Tr(s.Name), _sceneNow == s.Id ? Tr("عم تنرسم…") : made != null ? Tr("✓ جاهزة عندك") : size, made != null && now == made.Made, Scenes.Kinds.First(k => k.Id == s.Kind).Name, () => _ = WallMake(s));
            if (_wallBusy && _sceneNow != s.Id) tile.Opacity = 0.5;
            tiles.Children.Add(tile);
        }
        box.Children.Add(tiles);
        return box;
    }

    /// <summary>Where they're kept, how much room is left there, and another place for them.</summary>
    void WallPlace(Panel box)
    {
        static long Room(string dir) { try { return new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace; } catch (Exception) { return 0; } }
        const double Giga = 1024.0 * 1024 * 1024;
        string own = Wallpapers.Own;
        long room = Room(own);
        var line = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        line.Children.Add(new TextBlock { Text = Tr("بتنحفظ بـ"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        line.Children.Add(new TextBlock { Text = own, FlowDirection = FlowDirection.LeftToRight, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 380, ToolTip = own });
        line.Children.Add(new TextBlock { Text = Tf($"(فاضي {room / Giga:0} غيغا)"), Style = (Style)FindResource("DimText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 12, 0) });
        void Go(string dir)
        {
            _sceneForLive = false;
            _sceneSaid = Walls.Settle(dir) ?? "";
            BuildWall();
        }
        var change = WallButton(Tr("غيّر المكان"), () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Tr("وين بدك تنحفظ الخلفيات؟"), InitialDirectory = Directory.Exists(own) ? own : Path.GetPathRoot(own) };
            if (dlg.ShowDialog(this) == true) Go(dlg.FolderName);
        }, enabled: !_wallBusy);
        (change.Padding, change.Margin) = (new Thickness(10, 3, 10, 3), new Thickness(0, 0, 8, 0));
        line.Children.Add(change);
        if (Wl.Place != "")
        {
            var back = WallButton(Tr("رجّعه للأصلي"), () => Go(""), enabled: !_wallBusy);
            (back.Padding, back.Margin) = (new Thickness(10, 3, 10, 3), new Thickness(0, 0, 8, 0));
            line.Children.Add(back);
        }
        box.Children.Add(line);

        // Little room here, much more elsewhere: one press.
        if (Wl.Place == "" && room < 25 * Giga)
        {
            var other = DriveInfo.GetDrives().Where(d => { try { return d.IsReady && d.DriveType == DriveType.Fixed && d.AvailableFreeSpace > 2 * room && d.AvailableFreeSpace > 25 * Giga; } catch (Exception) { return false; } }).MaxBy(d => d.AvailableFreeSpace);
            if (other != null)
            {
                var tip = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
                tip.Children.Add(new TextBlock { Text = Tf($"القرص {own[..1]} ما ضل فيه كتير، والقرص {other.Name[..1]} فاضي فيه {other.AvailableFreeSpace / Giga:0} غيغا."), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
                var there = WallButton(Tf($"احفظهن عالقرص {other.Name[..1]}"), () => Go(other.RootDirectory.FullName), enabled: !_wallBusy);
                (there.Padding, there.Margin) = (new Thickness(10, 3, 10, 3), new Thickness(0, 0, 8, 0));
                tip.Children.Add(there);
                box.Children.Add(tip);
            }
        }

        var left = Walls.Elsewhere();
        if (left.Count == 0) return;
        long size = left.Sum(i => { try { return new FileInfo(i.File).Length; } catch (Exception) { return 0; } });
        var bring = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        bring.Children.Add(new TextBlock { Text = (left.Count == 1 ? Tr("في خلفية وحدة لسا") : Tf($"عدد الخلفيات اللي لسا بالمكان القديم: {left.Count}")) + (left.Count == 1 ? Tr(" بالمكان القديم") : "") + Tf($" ({size / 1048576.0:0} ميغا)."), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        var move = WallButton(Tr("انقلهن لهون"), () => _ = WallGather(), enabled: !_wallBusy);
        (move.Padding, move.Margin) = (new Thickness(10, 3, 10, 3), new Thickness(0, 0, 8, 0));
        bring.Children.Add(move);
        box.Children.Add(bring);
    }

    async Task WallGather()
    {
        if (_wallBusy) return;
        (_wallBusy, _wallStop, _sceneNow, _sceneForLive, _sceneSaid) = (true, new(), "move", false, Tr("عم انقل الخلفيات…"));
        BuildWall();
        try
        {
            var (moved, error) = await Walls.Gather((n, of, p) => Dispatcher.BeginInvoke(() =>
            {
                if (_sceneNow != "move") return;
                if (_sceneSay != null) _sceneSay.Text = Tf($"عم انقل {n} من {of}…");
                if (_sceneBar != null) _sceneBar.Value = (n - 1 + p) / of;
            }), _wallStop.Token);
            _sceneSaid = (moved > 0 ? Tf($"✓ انتقل {moved}. ") : "") + (error ?? "");
        }
        catch (Exception ex) { _sceneSaid = Tr("ما زبط: ") + ex.Message; }
        finally { _wallBusy = false; _sceneNow = null; }
        if (NavWall.IsChecked == true) BuildWall();
    }

    /// <summary>How far the drawing is, in the card it was started from.</summary>
    void SceneProgress(Panel box, bool here)
    {
        if (!here) return;
        _sceneSay = new TextBlock { Text = _sceneSaid, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        _sceneBar = null;
        if (_sceneNow != null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var no = WallButton(Tr("إلغاء"), () => _wallStop?.Cancel());
            no.Margin = new Thickness(0);
            DockPanel.SetDock(no, Dock.Right);
            row.Children.Add(no);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            sp.Children.Add(_sceneSay);
            _sceneBar = new ProgressBar { Style = (Style)FindResource("Meter"), Maximum = 1, Margin = new Thickness(0, 7, 0, 0), Foreground = (Brush)FindResource("Accent") };
            sp.Children.Add(_sceneBar);
            row.Children.Add(sp);
            box.Children.Add(row);
        }
        else if (_sceneSaid != "") { _sceneSay.Margin = new Thickness(0, 0, 0, 12); box.Children.Add(_sceneSay); }
    }

    static readonly Dictionary<string, BitmapImage?> _scenePictures = new();
    static BitmapImage? ScenePicture(Scene s)
    {
        if (_scenePictures.TryGetValue(s.Id, out var b)) return b;
        try
        {
            b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.UriSource = new Uri($"pack://application:,,,/Assets/scenes/{s.Id}.jpg");
            b.EndInit();
            b.Freeze();
        }
        catch (Exception) { b = null; }
        return _scenePictures[s.Id] = b;
    }

    Task WallMake(Scene s) => WallDraw(s.Id, Tr(s.Name), (step, stop) => Walls.Make(s, _sceneLines, _sceneFps, step, stop));

    async Task WallDraw(string id, string name, Func<Action<double>, CancellationToken, Task<(WallItem? Item, string? Error)>> make)
    {
        if (_wallBusy) return;
        _wallBusy = true;
        _wallStop = new();
        _sceneNow = id;
        _sceneForLive = id == LiveArt.Scene.Id;
        _sceneSaid = Tf($"عم ارسم «{name}»…");
        string key = WallKey; // where it goes, even if another screen is picked meanwhile
        BuildWall();
        var watch = Stopwatch.StartNew();
        try
        {
            var (item, error) = await make(p => Dispatcher.BeginInvoke(() =>
            {
                if (_sceneNow != id) return;
                double left = p > 0.03 ? watch.Elapsed.TotalSeconds * (1 - p) / p : 0;
                _sceneSaid = Tf($"عم ارسم «{name}»… {p * 100:0}%") + (left <= 0 ? "" : left < 50 ? Tr(" · باقي أقل من دقيقة") : Tf($" · باقي تقريباً {Math.Max(1, Math.Round(left / 60)):0} دقيقة"));
                if (_sceneSay != null) _sceneSay.Text = _sceneSaid;
                if (_sceneBar != null) _sceneBar.Value = p;
            }), _wallStop.Token);
            if (item == null) _sceneSaid = error ?? Tr("ما زبط.");
            else
            {
                _sceneSaid = Tf($"✓ «{name}» صارت خلفيتك.");
                _wallSel = item.Id;
                Wl.Screens[key] = item.Id;
                Wl.On = true;
                WallSave();
            }
        }
        catch (Exception ex) { _sceneSaid = Tr("ما زبط: ") + ex.Message; }
        _sceneNow = null;
        _wallBusy = false;
        _wallStop = null;
        if (NavWall.IsChecked == true) BuildWall();
    }

    bool _wallPreviewing;
    async Task WallPreviews(List<WallPick> picks)
    {
        if (_wallPreviewing) return;
        _wallPreviewing = true;
        try { if (await Walls.MakePreviews(picks) && _engine != null && NavWall.IsChecked == true) BuildWall(); }
        catch (Exception ex) { App.Note(ex); }
        finally { _wallPreviewing = false; }
    }

    // ---------- one wallpaper ----------

    UIElement WallEditor(WallItem i)
    {
        var box = new StackPanel();
        box.Children.Add(H2(Tf($"إعدادات «{Scenes.Shown(i.Name)}»")));
        box.Children.Add(WallDim($"{Dims(i.W, i.H)} · {Fps(i.Fps)}{(i.Fps > 0 ? Tr(" بالثانية · ") + i.Codec + " · " + TimeSpan.FromSeconds(i.Seconds).ToString(i.Seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss") : "")}{(i.Hdr ? " · HDR" : "")}", -6, 12));

        box.Children.Add(WallSegs("wallfit", new[] { (WallFit.Fill, Tr("عبّي الشاشة")), (WallFit.Fit, Tr("بيّنها كلها")), (WallFit.Stretch, Tr("مدّها")) }, i.Fit, v => { i.Fit = v; WallSave(); }));
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 16, 0, 0) };
        void Slide(string label, double min, double max, double step, double now, Func<double, string> text, Action<double> set, string? hint = null) =>
            grid.Children.Add(GpuSlider(label, min, max, step, now, text, v => { set(v); Walls.Apply(); }, hint));
        string Signed(double v) => v == 0 ? Tr("عادي") : $"{v:+0;-0}";
        Slide(Tr("السطوع"), -100, 100, 5, i.Brightness, Signed, v => i.Brightness = (int)v, Tr("غمّقها شوي إذا الأيقونات مو مبينة"));
        Slide(Tr("التباين"), -100, 100, 5, i.Contrast, Signed, v => i.Contrast = (int)v);
        Slide(Tr("قوة الألوان"), -100, 100, 5, i.Saturation, Signed, v => i.Saturation = (int)v);
        if (i.Fps > 0) Slide(Tr("السرعة"), 0.25, 2, 0.05, i.Speed, v => $"×{v:0.##}", v => i.Speed = Math.Round(v, 2));
        if (i.Sound) Slide(Tr("صوتها"), 0, 100, 5, i.Volume, v => $"{v:0}%", v => i.Volume = (int)v, Wl.Sound ? null : Tr("الصوت مطفي للكل من تحت"));
        box.Children.Add(grid);

        if (Wl.Items.Count > 1 && Wl.Every > 0) box.Children.Add(WallSwitch(Tr("خليها ضمن التبديل التلقائي"), null, i.Turn, v => { i.Turn = v; WallSave(); }, 2));

        if (i.Fps > 0)
        {
            var result = WallDim(WallVerdict(i), 14);
            box.Children.Add(result);
        }
        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, -8) };
        if (i.Fps > 0)
            row.Children.Add(WallButton(i.Cards.Count == 0 ? Tr("افحص إذا كرتك بيلحّقها") : Tr("افحص مرة تانية"), async () =>
            {
                if (_wallBusy) return;
                _wallBusy = true;
                WallSay(Tr("عم قيس على كروتك… ثانيتين."));
                try { string? e = await Walls.Measure(i); _wallSaid = e ?? ""; }
                catch (Exception ex) { _wallSaid = Tr("ما زبط: ") + ex.Message; }
                finally { _wallBusy = false; }
                if (NavWall.IsChecked == true) BuildWall();
            }, "Btn", !_wallBusy));
        if (i.Fps > 0)
        {
            var big = Wallpapers.Screens().OrderByDescending(s => (long)s.Rect.Width * s.Rect.Height).First();
            var info = new VideoInfo(i.W, i.H, i.Fps, i.Seconds, i.Codec, i.Sound, i.Hdr);
            var seen = new HashSet<(int, int, double)> { (i.W & ~1, i.H & ~1, i.Fps) };
            foreach (double fps in new[] { Math.Max(60, big.Hz * 1.05), 60 })
            {
                var p = WallConvert.Plan(info, big.Rect.Width, big.Rect.Height, fps);
                if (seen.Add((p.W, p.H, p.Fps))) row.Children.Add(WallButton(Tf($"اعمل نسخة أخف ({p.H}p · {Math.Round(p.Fps)})"), () => _ = WallLighter(i, fps), "Btn", !_wallBusy));
            }
        }
        row.Children.Add(WallButton(Tr("رجّعها متل الأصل"), () => { (i.Brightness, i.Contrast, i.Saturation, i.Speed, i.Fit, i.Volume) = (0, 0, 0, 1, WallFit.Fill, 100); WallSave(); BuildWall(); }));
        row.Children.Add(WallButton(Tr("مكان الملف"), () => { try { Process.Start("explorer.exe", $"/select,\"{i.File}\"")?.Dispose(); } catch (Exception) { } }));
        row.Children.Add(WallButton(Tr("شيلها من القائمة"), () => WallForget(i)));
        if (Wallpapers.CanDelete(i))
        {
            Button drop = null!;
            bool sure = false;
            drop = WallButton(Tr("احذفها مع ملفها"), () => { if (sure) _ = WallDelete(i); else { sure = true; drop.Content = Tr("أكيد؟ بتروح عسلة المحذوفات"); } }, "DangerBtn", !_wallBusy);
            row.Children.Add(drop);
        }
        box.Children.Add(row);
        if (File.Exists(i.File) && !Wallpapers.CanDelete(i)) box.Children.Add(WallDim(Tr("ملفها جوا مجلد Steam، فمن هون بتنشال من القائمة بس. لتحذفها كلياً، الغي اشتراكك فيها من Wallpaper Engine.")));
        return box;
    }

    async Task WallLighter(WallItem i, double fps)
    {
        if (_wallBusy) return;
        _wallBusy = true;
        _wallStop = new();
        _wallSaid = Tr("عم اعمل النسخة…");
        BuildWall();
        try
        {
            var (copy, error) = await Walls.Lighter(i, fps, p => Dispatcher.BeginInvoke(() => WallSay(Tf($"عم اعمل النسخة… {p * 100:0}%"))), _wallStop.Token);
            _wallSaid = copy == null ? error ?? Tr("ما زبط.") : Tf($"✓ جاهزة: «{Scenes.Shown(copy.Name)}». الأصل بمكانه، والنسخة بمكان حفظ الخلفيات.");
            if (copy != null) _wallSel = copy.Id;
        }
        catch (Exception ex) { _wallSaid = Tr("ما زبط: ") + ex.Message; }
        _wallBusy = false;
        _wallStop = null;
        if (NavWall.IsChecked == true) BuildWall();
    }

    /// <summary>What the measurement means for this wallpaper.</summary>
    string WallVerdict(WallItem i)
    {
        if (i.Cards.Count == 0) return "";
        double hz = Wallpapers.Screens().FirstOrDefault()?.Hz ?? 60;
        var lines = i.Cards.OrderByDescending(c => c.Value).Select(c =>
        {
            bool small = Wl.Cards.FirstOrDefault(x => x.Name == c.Key)?.Integrated == true;
            string who = c.Key + (small ? Tr(" (المدمج)") : "");
            return c.Value >= i.Need * 1.5 ? Tf($"✓ {who}: بيلحّقها براحته ({c.Value:0} إطار بالثانية، وهي بدها {i.Need:0}).")
                : c.Value >= i.Need * 1.05 ? Tf($"✓ {who}: بيلحّقها، بس قريب من حدّه ({c.Value:0} من {i.Need:0}).")
                : Tf($"✗ {who}: ما بيلحّقها ({c.Value:0} إطار، وهي بدها {i.Need:0}). بتطلع أبطأ من الأصل.");
        }).ToList();
        if (i.Fps > hz * 1.05) lines.Add(Tf($"شاشتك {hz:0} هرتز، فبتشوف {hz:0} إطار من أصل {i.Fps:0}."));
        return string.Join("\n", lines);
    }

    // ---------- when it stops ----------

    static readonly (WallDo, string)[] WallDos = { (WallDo.Keep, Tr("خليها")), (WallDo.Mute, Tr("اكتم الصوت")), (WallDo.Pause, Tr("وقّفها")), (WallDo.Stop, Tr("طفيها")) };

    UIElement WallWhen(bool many)
    {
        var box = new StackPanel();
        box.Children.Add(H2(Tr("إيمتى توقف")));
        box.Children.Add(WallDim(Tr("«وقّفها» بتجمّدها على آخر صورة وبتسكّت صوتها. «طفيها» بتسكّرها كلها وبتفضّي ذاكرة الكرت والرام. بترجع لحالها لما يخلص السبب. البرنامج المصغّر ما بينحسب مفتوح."), -4, 10));
        void Row(string label, string group, WallDo now, Action<WallDo> set)
        {
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var segs = WallSegs(group, WallDos, now, v => { set(v); WallSave(); });
            DockPanel.SetDock(segs, Dock.Right);
            d.Children.Add(segs);
            d.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            box.Children.Add(d);
        }
        Row(Tr("لعبة شغّالة"), "wgame", Wl.Game, v => Wl.Game = v);
        Row(Tr("أي برنامج مفتوح"), "wopen", Wl.Open, v => Wl.Open = v);
        Row(Tr("برنامج ملء الشاشة"), "wfull", Wl.Full, v => Wl.Full = v);
        Row(Tr("النوافذ مغطيتها كلها"), "wcov", Wl.Covered, v => Wl.Covered = v);
        Row(Tr("في صوت من برنامج تاني"), "wsnd", Wl.OtherSound, v => Wl.OtherSound = v);
        Row(Tr("اللابتوب عالبطارية"), "wbat", Wl.Battery, v => Wl.Battery = v);
        if (many) box.Children.Add(WallSwitch(Tr("وقّف كل الشاشات سوا"), Tr("إذا تغطت وحدة منهن، بيوقفوا الكل."), Wl.Together, v => { Wl.Together = v; WallSave(); }, 4));

        box.Children.Add(H2(Tr("برامج معينة"), 16));
        foreach (var r in Wl.Rules.ToList())
        {
            var d = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            d.Children.Add(new TextBlock { Text = r.App, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Width = 150, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = r.App });
            string g = "wr" + Wl.Rules.IndexOf(r);
            d.Children.Add(WallSegs(g + "w", new[] { (false, Tr("لما يكون مفتوح")), (true, Tr("لما يكون قدامي")) }, r.Front, v => { r.Front = v; WallSave(); }));
            var what = WallSegs(g + "d", WallDos, r.Do, v => { r.Do = v; WallSave(); });
            what.Margin = new Thickness(8, 0, 8, 0);
            d.Children.Add(what);
            var x = WallButton(Tr("شيل"), () => { Wl.Rules.Remove(r); WallSave(); BuildWall(); });
            x.Margin = new Thickness(0); x.Padding = new Thickness(10, 5, 10, 5);
            d.Children.Add(x);
            box.Children.Add(d);
        }
        var add = WallButton(_wallAddRule ? Tr("سكّر القائمة") : Tr("ضيف برنامج"), () => { _wallAddRule = !_wallAddRule; BuildWall(); });
        add.HorizontalAlignment = HorizontalAlignment.Left;
        box.Children.Add(add);
        if (_wallAddRule)
        {
            box.Children.Add(WallDim(Tr("البرامج المفتوحة هلق:"), 2, 6));
            var apps = new WrapPanel();
            foreach (var name in OpenApps().Where(a => Wl.Rules.All(r => !r.App.Equals(a, StringComparison.OrdinalIgnoreCase))))
                apps.Children.Add(WallButton(name, () => { Wl.Rules.Add(new() { App = name }); _wallAddRule = false; WallSave(); BuildWall(); }));
            box.Children.Add(apps);
        }
        return box;
    }

    static List<string> OpenApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
                try { if (p.Id != Environment.ProcessId && p.MainWindowHandle != 0 && p.ProcessName is not ("explorer" or "TextInputHost" or "ApplicationFrameHost" or "SystemSettings")) names.Add(p.ProcessName); } catch (Exception) { }
        return names.ToList();
    }

    // ---------- sound, turns, performance ----------

    UIElement WallSoundCard()
    {
        var box = new StackPanel();
        box.Children.Add(H2(Tr("الصوت")));
        box.Children.Add(WallSwitch(Tr("شغّل صوت الخلفية"), Tr("للفيديوهات اللي فيها صوت. إذا عندك أكتر من شاشة، بتسمع وحدة بس."), Wl.Sound, v => { Wl.Sound = v; WallSave(); BuildWall(); }, 0));
        if (Wl.Sound)
        {
            var s = GpuSlider(Tr("قوة الصوت"), 0, 100, 5, Wl.Volume, v => $"{v:0}%", v => { Wl.Volume = (int)v; Walls.Apply(); }, null);
            s.Width = 320; s.HorizontalAlignment = HorizontalAlignment.Left; s.Margin = new Thickness(0, 14, 0, 0);
            box.Children.Add(s);
        }
        return box;
    }

    UIElement WallTurns()
    {
        var box = new StackPanel();
        box.Children.Add(H2(Tr("التبديل التلقائي")));
        box.Children.Add(WallSegs("wevery", new[] { (0, Tr("مطفي")), (5, Tr("كل 5 دقايق")), (15, Tr("كل ربع ساعة")), (30, Tr("كل نص ساعة")), (60, Tr("كل ساعة")), (1440, Tr("كل يوم")) }, Wl.Every, v => { Wl.Every = v; WallSave(); BuildWall(); }, true));
        box.Children.Add(WallSwitch(Tr("بدّلها كل ما يشتغل الجهاز"), null, Wl.AtStart, v => { Wl.AtStart = v; WallSave(); }));
        if (Wl.Every > 0 || Wl.AtStart) box.Children.Add(WallSwitch(Tr("بترتيب عشوائي"), null, Wl.Shuffle, v => { Wl.Shuffle = v; WallSave(); }));
        if (Wl.Every > 0) box.Children.Add(WallDim(Tr("الوقت بينحسب وهي شغّالة بس، مو وهي موقفة."), 8));
        return box;
    }

    UIElement WallSpeed()
    {
        var box = new StackPanel();
        box.Children.Add(H2(Tr("الأداء")));
        box.Children.Add(new TextBlock { Text = Tr("على أي كرت تشتغل:"), Margin = new Thickness(0, 0, 0, 6) });
        var cards = new List<(string, string)> { ("auto", Tr("تلقائي")) };
        if (Wl.Cards.FirstOrDefault(c => c.Integrated) is { } small) cards.Add(("integrated", Tf($"المدمج ({small.Name})")));
        cards.AddRange(Wl.Cards.Where(c => !c.Integrated).Select(c => (c.Name, c.Name)));
        if (cards.All(c => c.Item1 != Wl.Card)) cards.Add((Wl.Card, Wl.Card == "integrated" ? Tr("المدمج (مو موجود هلق)") : Wl.Card + Tr(" (مو موجود هلق)")));
        box.Children.Add(WallSegs("wcard", cards, Wl.Card, v => { Wl.Card = v; WallSave(); }, true));
        box.Children.Add(WallDim(Tr("تلقائي: الكرت الموصولة عليه الشاشة، وإذا ما لحّق بيحوّل لحاله على التاني. على اللابتوب هاد بيكون المدمج، فالكرت الكبير بيضل نايم والبطارية بتطول."), 6, 14));
        box.Children.Add(new TextBlock { Text = Tr("أكتر شي كم إطار بالثانية:"), Margin = new Thickness(0, 0, 0, 6) });
        box.Children.Add(WallSegs("wlimit", new[] { (0, Tr("قد الشاشة")), (120, "120"), (60, "60"), (30, "30") }, Wl.Limit is 0 or 30 or 60 or 120 ? Wl.Limit : 0, v => { Wl.Limit = v; WallSave(); }));
        box.Children.Add(new TextBlock { Text = Tr("دقة الرسم:"), Margin = new Thickness(0, 14, 0, 6) });
        box.Children.Add(WallSegs("wqual", new[] { (100, Tr("كاملة")), (75, "75%"), (50, Tr("نص")) }, Wl.Quality is 100 or 75 or 50 ? Wl.Quality : 100, v => { Wl.Quality = v; WallSave(); }));
        box.Children.Add(WallDim(Tr("الخلفية بتشتغل ببرنامج صغير منفصل. لما تفتح لعبة بيتسكّر كله، فما بيضل منها شي لا عالكرت ولا بالرام."), 14));
        return box;
    }

    // ---------- files dropped on the window ----------

    [DllImport("shell32.dll")] static extern void DragAcceptFiles(nint hwnd, bool accept);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFileW(nint drop, uint index, StringBuilder? name, uint size);
    [DllImport("shell32.dll")] static extern void DragFinish(nint drop);
    [DllImport("ole32.dll")] static extern int RevokeDragDrop(nint hwnd);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(nint hwnd, uint msg, uint action, nint info);

    /// <summary>
    /// The old way of dropping files: the newer one is blocked between Explorer and a program that runs as administrator.
    /// </summary>
    void InitDrop()
    {
        nint hwnd = new WindowInteropHelper(this).EnsureHandle();
        RevokeDragDrop(hwnd); // WPF signs every window up for the new way, and Explorer then never tries the old one
        foreach (uint msg in new uint[] { 0x0233, 0x004A, 0x0049 }) ChangeWindowMessageFilterEx(hwnd, msg, 1, 0); // WM_DROPFILES, WM_COPYDATA, WM_COPYGLOBALDATA
        HwndSource.FromHwnd(hwnd)?.AddHook((nint h, int msg, nint w, nint l, ref bool handled) =>
        {
            if (msg != 0x0233) return 0;
            handled = true;
            var files = new List<string>();
            uint n = DragQueryFileW(w, 0xFFFFFFFF, null, 0);
            for (uint i = 0; i < n; i++)
            {
                var name = new StringBuilder((int)DragQueryFileW(w, i, null, 0) + 1);
                DragQueryFileW(w, i, name, (uint)name.Capacity);
                files.Add(name.ToString());
            }
            DragFinish(w);
            Dispatcher.BeginInvoke(async () =>
            {
                if (NavWall.IsChecked != true) return;
                await WallImport((await Task.Run(() => Wallpapers.Expand(files))).Select(f => (f, (string?)null)).ToList(), Tr("ما لقيت فيديو ولا صورة بيلي رميته."));
            });
            return 0;
        });
        NavWall.Checked += (_, _) => DragAcceptFiles(hwnd, true);   // only while the page is open
        NavWall.Unchecked += (_, _) => DragAcceptFiles(hwnd, false);
        if (NavWall.IsChecked == true) DragAcceptFiles(hwnd, true);
    }
}
