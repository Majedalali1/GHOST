using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GameHUD;

/// <summary>Look → live wallpapers → a picture of your own, brought to life: pick it, choose what moves, look at it, make it.</summary>
public partial class ControlPanel
{
    static string _livePic = "";
    static readonly HashSet<string> _liveOn = new(LiveArt.Usual);
    static double _liveForce = 1;
    string _liveSaid = "";
    TextBlock? _liveSay;
    MediaElement? _livePlayer;
    string? _liveFile;             // the small one being shown
    string _liveShows = "";        // what it was made from
    CancellationTokenSource? _liveStop;

    LiveArt LiveNow => LiveArt.Of(_livePic, _liveOn, _liveForce);

    UIElement WallLive(List<WallView> screens)
    {
        var box = new StackPanel();
        box.Children.Add(H2(Tr("خلّي صورتك حيّة")));
        box.Children.Add(WallDim(Tr("أي صورة عندك، متل لقطة من لعبتك: البرنامج بيلاقي السما والنار والشجر فيها لحاله وبيحرّكهن، وبيعملها فيديو بيضل يلف بدون ما تحس."), 0, 12));
        bool have = _livePic != "" && File.Exists(_livePic);
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        row.Children.Add(WallButton(have ? Tr("غيّر الصورة") : Tr("اختار صورة"), LivePick, have ? "Btn" : "Primary", !_wallBusy));
        if (have) row.Children.Add(WallButton(Tr("اعملها خلفية"), LiveMake, "Primary", !_wallBusy));
        box.Children.Add(row);
        SceneProgress(box, _sceneForLive);
        if (!have) return box;

        // the picture, moving
        var (w, h) = Wallpapers.SceneSize(540, Wl.Layout, screens);
        double wide = Math.Min(560, 330.0 * w / h);
        if (_livePlayer?.Parent is Panel was) was.Children.Remove(_livePlayer);
        var show = new Grid { Width = wide, Height = wide * h / w, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 12), ClipToBounds = true };
        show.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = WallPicture(_livePic, 720) is { } p ? new ImageBrush(p) { Stretch = Stretch.UniformToFill } : (Brush)FindResource("Hover") });
        if (_livePlayer != null) show.Children.Add(_livePlayer);
        _liveSay = new TextBlock { Text = _liveSaid, Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        show.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0xB8, 0, 0, 0)), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Child = _liveSay });
        box.Children.Add(show);
        LiveSay(_liveSaid);

        box.Children.Add(WallDim(Tr("شو بدك يتحرك أو ينضاف:"), 0, 6));
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var (id, name) in LiveArt.Effects)
        {
            Button c = null!;
            c = WallButton(name, () =>
            {
                if (!_liveOn.Remove(id)) _liveOn.Add(id);
                c.Style = (Style)FindResource(_liveOn.Contains(id) ? "Primary" : "Btn");
                _ = LiveLook();
            }, _liveOn.Contains(id) ? "Primary" : "Btn");
            c.Padding = new Thickness(12, 5, 12, 5);
            chips.Children.Add(c);
        }
        box.Children.Add(chips);
        var force = new StackPanel { Orientation = Orientation.Horizontal };
        force.Children.Add(new TextBlock { Text = Tr("القوة:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        force.Children.Add(WallSegs("wlforce", new[] { (0.6, Tr("هادية")), (1.0, Tr("وسط")), (1.6, Tr("قوية")) }, _liveForce, v => { _liveForce = v; _ = LiveLook(); }));
        box.Children.Add(force);
        var (fw, fh) = Wallpapers.SceneSize(_sceneLines, Wl.Layout, screens);
        box.Children.Add(WallDim(Tf($"بتنعمل بمقاس {Dims(fw, fh)} و{_sceneFps} إطار، حوالي {Scenes.Size(LiveArt.Scene, fw, fh, _sceneFps) / 1e6:0} ميغا. غيّر الدقة والإطارات من فوق، بالخلفيات الجاهزة."), 10));
        if (_liveShows != LiveNow.ToString()) _ = LiveLook();
        return box;
    }

    void LiveSay(string text)
    {
        _liveSaid = text;
        if (_liveSay == null) return;
        _liveSay.Text = text;
        ((UIElement)_liveSay.Parent).Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    void LivePick()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Tr("اختار صورة"), InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Filter = Tf($"صور|{string.Join(";", WallFiles.Pictures.Select(x => "*" + x))}|كل الملفات|*.*"),
        };
        if (dlg.ShowDialog(this) != true) return;
        _livePic = dlg.FileName;
        _sceneForLive = true;
        _sceneSaid = "";
        LiveDrop();
        BuildWall();
    }

    /// <summary>Draws the small one again after something changed, a moment later so that a few clicks make one drawing.</summary>
    async Task LiveLook()
    {
        _liveStop?.Cancel();
        var mine = _liveStop = new CancellationTokenSource();
        if (Walls.Quiet || _livePic == "" || _wallBusy) return; // it comes again when the page is built anew
        var art = LiveNow;
        LiveSay(Tr("عم جهّز المعاينة…"));
        try
        {
            await Task.Delay(400);
            if (mine.IsCancellationRequested) return;
            var (file, error) = await Walls.Try(art, mine.Token);
            if (mine.IsCancellationRequested) { LiveDelete(file); return; }
            if (file == null) { LiveSay(error ?? Tr("ما زبطت المعاينة.")); return; }
            string? old = _liveFile;
            _liveFile = file;
            _liveShows = art.ToString();
            LiveShow(file);
            LiveDelete(old);
        }
        catch (Exception ex) { App.Note(ex); if (_liveStop == mine) LiveSay(Tr("ما زبطت المعاينة: ") + ex.Message); }
    }

    void LiveShow(string file)
    {
        if (_livePlayer != null) { _livePlayer.Close(); (_livePlayer.Parent as Panel)?.Children.Remove(_livePlayer); }
        var p = _livePlayer = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, IsMuted = true, Stretch = Stretch.UniformToFill, Source = new Uri(file), Visibility = Visibility.Hidden };
        p.MediaOpened += (_, _) => { p.Visibility = Visibility.Visible; LiveSay(""); };
        p.MediaEnded += (_, _) => { p.Position = TimeSpan.Zero; p.Play(); };
        p.MediaFailed += (_, e) => LiveSay(Tr("ويندوز ما قدر يعرض المعاينة، بس الخلفية بتنعمل عادي."));
        if ((_liveSay?.Parent as FrameworkElement)?.Parent is Grid show) show.Children.Insert(1, p);
        p.Play();
        _livePlays = true;
    }

    bool _livePlays;
    /// <summary>The small one only plays while someone can be looking at it.</summary>
    void LivePlay()
    {
        if (_livePlayer == null) return;
        bool want = NavWall.IsChecked == true && IsVisible && IsActive && WindowState != WindowState.Minimized;
        if (want == _livePlays) return;
        _livePlays = want;
        if (want) _livePlayer.Play(); else _livePlayer.Pause();
    }

    void LiveDrop()
    {
        _liveStop?.Cancel();
        if (_livePlayer != null) { _livePlayer.Close(); (_livePlayer.Parent as Panel)?.Children.Remove(_livePlayer); _livePlayer = null; }
        LiveDelete(_liveFile);
        _liveFile = null;
        _liveShows = "";
    }

    /// <summary>For pictures of the page in tests: a picture and its small video, ready.</summary>
    internal void LiveDemo(string picture, string video) { _livePic = picture; _liveShows = LiveNow.ToString(); LiveShow(video); }

    static void LiveDelete(string? file) { try { if (file != null) File.Delete(file); } catch (Exception) { } }

    void LiveMake()
    {
        _liveStop?.Cancel(); // the card has one thing to draw at a time
        var art = LiveNow;
        _ = WallDraw(LiveArt.Scene.Id, Path.GetFileNameWithoutExtension(art.Picture), (step, stop) => Walls.Make(art, _sceneLines, _sceneFps, step, stop));
    }
}
