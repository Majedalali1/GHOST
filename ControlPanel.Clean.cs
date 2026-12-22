using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GameHUD;

/// <summary>The clean-up page: scan, tick what to clean, clean.</summary>
public partial class ControlPanel
{
    List<CleanItem>? _clean;
    readonly HashSet<string> _cleanPicked = new();
    bool _cleanBusy;
    string _cleanReport = "";

    void BuildClean(bool rescan = false)
    {
        CleanPage.Children.Clear();
        var box = new StackPanel();
        box.Children.Add(H2(Tr("شو في للتنظيف")));
        if (_clean == null || rescan)
        {
            box.Children.Add(new TextBlock { Text = Tr("عم نفحص القرص…"), Style = (Style)FindResource("DimText") });
            CleanPage.Children.Add(Card(box));
            if (_cleanBusy) return;
            _cleanBusy = true;
            Task.Run(Cleanup.Scan).ContinueWith(t => Dispatcher.Invoke(() =>
            {
                _cleanBusy = false;
                _clean = t.IsCompletedSuccessfully ? t.Result : new();
                _cleanPicked.Clear();
                foreach (var it in _clean.Where(i => i.Default)) _cleanPicked.Add(it.Id);
                if (PageClean.Visibility == Visibility.Visible) BuildClean();
            }));
            return;
        }

        var total = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
        void UpdateTotal() => total.Text = Tf($"المحدد: {SaveBackups.Size(_clean.Where(i => _cleanPicked.Contains(i.Id)).Sum(i => i.Size))} من {SaveBackups.Size(_clean.Sum(i => i.Size))}");
        if (_clean.Count == 0) box.Children.Add(new TextBlock { Text = Tr("✓ نضيف، ما في شي يستاهل."), Style = (Style)FindResource("DimText") });
        else box.Children.Add(total);
        foreach (var it in _clean)
        {
            var item = it;
            var cb = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = _cleanPicked.Contains(it.Id), Margin = new Thickness(0, 4, 0, 4) };
            var row = new DockPanel();
            var size = new TextBlock { Text = SaveBackups.Size(it.Size), FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            var label = new StackPanel();
            label.Children.Add(new TextBlock { Text = it.Name, FontWeight = FontWeights.SemiBold });
            var hint = new TextBlock { Text = it.Hint, Style = (Style)FindResource("DimText") };
            if (it.Id == "bin") hint.Foreground = (Brush)FindResource("Warn");
            label.Children.Add(hint);
            row.Children.Add(label);
            cb.Content = row;
            cb.Click += (_, _) => { if (cb.IsChecked == true) _cleanPicked.Add(item.Id); else _cleanPicked.Remove(item.Id); UpdateTotal(); };
            box.Children.Add(cb);
        }
        UpdateTotal();

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var go = new Button { Style = (Style)FindResource("Primary"), Content = Tr("نظّف المحدد"), Padding = new Thickness(16, 7, 16, 7) };
        var again = new Button { Style = (Style)FindResource("Btn"), Content = Tr("افحص من جديد"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 7, 12, 7) };
        again.Click += (_, _) => { _cleanReport = ""; BuildClean(true); };
        var result = new TextBlock { Text = _cleanReport, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = _cleanReport == "" ? Visibility.Collapsed : Visibility.Visible };
        go.Click += (_, _) =>
        {
            var chosen = _clean.Where(i => _cleanPicked.Contains(i.Id)).ToList();
            if (chosen.Count == 0) return;
            if (chosen.Any(i => i.Id == "bin") &&
                MessageBox.Show(this, Tr("سلة المحذوفات رح تنفضى نهائياً، واللي فيها ما بيرجع. كمّل؟"), "GameHUD", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            go.IsEnabled = again.IsEnabled = false;
            go.Content = Tr("عم ينظّف…");
            Task.Run(() => Cleanup.Run(chosen)).ContinueWith(t => Dispatcher.Invoke(() =>
            {
                _cleanReport = t.IsCompletedSuccessfully ? Tf($"✓ فضي {SaveBackups.Size(t.Result.Freed)}\n") + string.Join("\n", t.Result.Report) : Tr("✗ ما زبط: ") + t.Exception?.InnerException?.Message;
                BuildClean(true);
            }));
        };
        btns.Children.Add(go); btns.Children.Add(again);
        box.Children.Add(btns);
        box.Children.Add(result);
        CleanPage.Children.Add(Card(box));
    }
}
