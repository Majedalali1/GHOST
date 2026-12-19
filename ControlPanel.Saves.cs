using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GameHUD;

/// <summary>The save backups page: each game's save folder, its copies, back up now, put one back.</summary>
public partial class ControlPanel
{
    List<SaveTarget>? _saves;
    bool _savesBusy;

    void BuildSaves(bool rescan = false)
    {
        SavesPage.Children.Clear();
        var top = new StackPanel();
        var d = new DockPanel();
        var open = new Button { Style = (Style)FindResource("Btn"), Content = "افتح مجلد النسخ", VerticalAlignment = VerticalAlignment.Top };
        open.Click += (_, _) => { Directory.CreateDirectory(SaveBackups.Root); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + SaveBackups.Root + "\""))?.Dispose(); };
        DockPanel.SetDock(open, Dock.Right);
        d.Children.Add(open);
        var auto = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.SaveAuto };
        var al = new StackPanel();
        al.Children.Add(new TextBlock { Text = "انسخ ملفات الحفظ لحالها كل ما تفتح لعبة", FontWeight = FontWeights.SemiBold });
        al.Children.Add(new TextBlock { Text = $"نسخة وحدة كل نص ساعة بالكتير، وبيضل آخر {SaveBackups.Keep} نسخة لكل لعبة.", Style = (Style)FindResource("DimText") });
        auto.Content = al;
        auto.Click += (_, _) => { S.SaveAuto = auto.IsChecked == true; S.Save(); };
        d.Children.Add(auto);
        top.Children.Add(d);
        SavesPage.Children.Add(Card(top));

        if (_saves != null && !rescan) { FillSaves(); return; }
        SavesPage.Children.Add(new TextBlock { Text = "عم دوّر على ملفات الحفظ…", Style = (Style)FindResource("DimText") });
        if (_savesBusy) return;
        _savesBusy = true;
        var play = _host.Play;
        var games = _games;
        Task.Run(() => SaveBackups.Find(games ?? GameLibrary.Scan(S, play), S)).ContinueWith(t => Dispatcher.Invoke(() =>
        {
            _savesBusy = false;
            _saves = t.IsCompletedSuccessfully ? t.Result : new();
            if (PageSaves.Visibility == Visibility.Visible) BuildSaves();
        }));
    }

    void FillSaves()
    {
        if (_saves == null) return;
        foreach (var t in _saves.Where(x => x.Folder != "").OrderByDescending(x => x.Game.LastPlayed ?? DateTime.MinValue))
            SavesPage.Children.Add(SaveCard(t));
        var missing = _saves.Where(x => x.Folder == "").ToList();
        if (missing.Count > 0)
        {
            var box = new StackPanel();
            box.Children.Add(H2("ما لقيت وين بتحفظ"));
            box.Children.Add(new TextBlock { Text = "ألعاب أونلاين بتحفظ عالسيرفر، أو مجلدها بمكان غريب. إذا بتعرف وينه حدده بإيدك.", Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -4, 0, 8) });
            foreach (var t in missing)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var pick = new Button { Style = (Style)FindResource("Btn"), Content = "حدد المجلد", Padding = new Thickness(10, 3, 10, 3) };
                var target = t;
                pick.Click += (_, _) => PickSaveFolder(target);
                DockPanel.SetDock(pick, Dock.Right);
                row.Children.Add(pick);
                row.Children.Add(new TextBlock { Text = t.Game.Name, VerticalAlignment = VerticalAlignment.Center });
                box.Children.Add(row);
            }
            SavesPage.Children.Add(Card(box));
        }
    }

    FrameworkElement SaveCard(SaveTarget t)
    {
        var box = new StackPanel();
        var head = new DockPanel();
        bool autoOn = !S.SaveAutoOff.Contains(t.Key);
        var auto = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = autoOn, Content = "تلقائي", VerticalAlignment = VerticalAlignment.Center };
        auto.Click += (_, _) =>
        {
            if (auto.IsChecked == true) S.SaveAutoOff.Remove(t.Key); else if (!S.SaveAutoOff.Contains(t.Key)) S.SaveAutoOff.Add(t.Key);
            S.Save();
        };
        DockPanel.SetDock(auto, Dock.Right);
        head.Children.Add(auto);
        head.Children.Add(new TextBlock { Text = t.Game.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        box.Children.Add(head);
        string last = t.Backups.Count > 0 ? $"آخر نسخة {Ago(t.Backups[0].When)} · {t.Backups.Count} نسخة" : "ما في نسخ لسا";
        box.Children.Add(new TextBlock { Text = $"{SaveBackups.Size(t.Size)} · {last}" + (t.ByHand ? " · المجلد محدد بإيدك" : ""), Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 2, 0, 0) });
        box.Children.Add(new TextBlock { Text = t.Folder, Style = (Style)FindResource("DimText"), FontSize = 11, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 10) });

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        var btns = new WrapPanel();
        Button B(string text, Action a, bool primary = false)
        {
            var b = new Button { Style = (Style)FindResource(primary ? "Primary" : "Btn"), Content = text, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) => a();
            btns.Children.Add(b);
            return b;
        }
        B("انسخ هلق", () =>
        {
            status.Visibility = Visibility.Visible;
            status.Text = "عم ينسخ…";
            Task.Run(() => SaveBackups.Backup(t, "يدوي")).ContinueWith(r => Dispatcher.Invoke(() =>
            {
                status.Text = r.IsCompletedSuccessfully ? "✓ انعملت نسخة" : "✗ ما زبط: " + r.Exception?.InnerException?.Message;
                if (r.IsCompletedSuccessfully) BuildSaves();
            }));
        }, true);
        var restore = B("رجّع نسخة ▾", () => { });
        if (t.Backups.Count == 0) restore.IsEnabled = false;
        var menu = new ContextMenu { FlowDirection = FlowDirection.RightToLeft };
        foreach (var bk in t.Backups)
        {
            var item = new MenuItem { Header = $"{bk.When:yyyy/MM/dd  HH:mm}  ·  {SaveBackups.Size(bk.Size)}" + (bk.Why != "" ? $"  ·  {bk.Why}" : "") };
            var zip = bk.Zip;
            item.Click += (_, _) => RestoreSave(t, zip, bk.When, status);
            menu.Items.Add(item);
        }
        restore.ContextMenu = menu;
        restore.Click += (_, _) => { if (menu.Items.Count > 0) { menu.PlacementTarget = restore; menu.IsOpen = true; } };
        B("افتح المجلد", () => Process.Start(new ProcessStartInfo("explorer.exe", "\"" + t.Folder + "\""))?.Dispose());
        B("غيّر المجلد", () => PickSaveFolder(t));
        box.Children.Add(btns);
        box.Children.Add(status);
        return Card(box);
    }

    void RestoreSave(SaveTarget t, string zip, DateTime when, TextBlock status)
    {
        if (GameLibrary.Running(new[] { t.Game }).Count > 0)
        {
            MessageBox.Show(this, $"سكّر «{t.Game.Name}» أول، وبعدين رجّع النسخة.", "GameHUD");
            return;
        }
        if (MessageBox.Show(this, $"رح ترجع ملفات حفظ «{t.Game.Name}» متل ما كانت بـ {when:yyyy/MM/dd HH:mm}.\n\nقبلها بنعمل نسخة من الحفظ الحالي (اسمها «قبل الاسترجاع») إذا حبيت ترجع عنه.\n\nكمّل؟",
                "GameHUD", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        status.Visibility = Visibility.Visible;
        status.Text = "عم يرجّع…";
        Task.Run(() => SaveBackups.Restore(t, zip)).ContinueWith(r => Dispatcher.Invoke(() =>
        {
            status.Text = r.IsCompletedSuccessfully ? "✓ رجعت النسخة. افتح اللعبة وتأكد." : "✗ ما زبط: " + r.Exception?.InnerException?.Message;
            if (r.IsCompletedSuccessfully) BuildSaves(true);
        }));
    }

    void PickSaveFolder(SaveTarget t)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = $"وين بتحفظ «{t.Game.Name}»؟" };
        if (Directory.Exists(t.Folder)) dlg.InitialDirectory = t.Folder;
        if (dlg.ShowDialog(this) != true) return;
        S.SaveFolders[t.Key] = dlg.FolderName;
        S.Save();
        BuildSaves(true);
    }
}
