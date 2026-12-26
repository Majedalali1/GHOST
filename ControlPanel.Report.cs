using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace GameHUD;

/// <summary>Reporting a problem, on the General page: the person writes, sees all that's in the report, and sends it.</summary>
public partial class ControlPanel
{
    TextBox? _reportWords;
    TextBlock? _reportSaid, _reportRest;
    CheckBox? _reportError;
    StackPanel? _reportForm;
    Button? _reportOpen, _reportCopy;
    string _reportLast = "", _reportAll = "";

    /// <summary>For tests: a made-up log, and where the page's address goes instead of the browser.</summary>
    internal string ReportLog = Report.LogPath;
    internal Action<string> ReportGo = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    void BuildReport()
    {
        ReportBody.Children.Clear();
        var top = new DockPanel();
        _reportOpen = new Button { Style = (Style)FindResource("Btn"), Content = Tr("اكتب بلاغ"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        _reportOpen.Click += (_, _) => OpenReport();
        DockPanel.SetDock(_reportOpen, Dock.Right);
        top.Children.Add(_reportOpen);
        var about = new StackPanel();
        var head = H2(Tr("بلّغ عن مشكلة"));
        head.Margin = new Thickness(0, 0, 0, 2);
        about.Children.Add(head);
        about.Children.Add(Dim(Tr("صار شي غلط؟ اكتبه، والبرنامج بيجهّز البلاغ مع نسخته وآخر خطأ صار. ما بينبعت شي لحاله.")));
        top.Children.Add(about);
        ReportBody.Children.Add(top);

        _reportForm = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 0) };
        _reportWords = new TextBox { FlowDirection = Dir, MaxLength = 1500, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 78, VerticalContentAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(_reportWords, Tr("شو صار معك؟"));
        _reportWords.TextChanged += (_, _) => ShowReport();
        _reportForm.Children.Add(new TextBlock { Text = Tr("شو صار معك؟"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        _reportForm.Children.Add(_reportWords);
        _reportError = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = true, Margin = new Thickness(0, 12, 0, 0), Content = new TextBlock { Text = Tr("ضيف آخر خطأ سجّله البرنامج") } };
        _reportError.Click += (_, _) => ShowReport();
        _reportForm.Children.Add(_reportError);
        _reportForm.Children.Add(new TextBlock { Text = Tr("هاد كل اللي بالبلاغ:"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) });
        TextBlock Part() => new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = (Brush)FindResource("Dim") };
        var all = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        all.Children.Add(_reportSaid = Part());
        all.Children.Add(_reportRest = Part());
        _reportRest.FlowDirection = FlowDirection.LeftToRight; // versions and errors are English in every language
        _reportForm.Children.Add(new Border
        {
            Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Padding = new Thickness(12, 10, 12, 10),
            Child = new ScrollViewer { MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = all },
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 8) };
        var send = new Button { Style = (Style)FindResource("Primary"), Content = Tr("افتح صفحة الإرسال") };
        send.Click += (_, _) => { try { ReportGo(Report.Link(_reportWords.Text, ReportPc, ReportError)); } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { CopyReport(); } };
        row.Children.Add(send);
        _reportCopy = new Button { Style = (Style)FindResource("Btn"), Content = Tr("انسخ البلاغ"), Margin = new Thickness(8, 0, 0, 0) };
        _reportCopy.Click += (_, _) => CopyReport();
        row.Children.Add(_reportCopy);
        _reportForm.Children.Add(row);
        _reportForm.Children.Add(Dim(Tr("الصفحة على GitHub، وبدها حساب مجاني. البلاغ بيشوفه الكل، فلا تكتب فيه شي خاص. اسمك ومجلداتك وعناوين الشبكة منشيلها من الخطأ لحالنا.")));
        ReportBody.Children.Add(_reportForm);
    }

    string ReportPc => string.Join(", ", new[] { _host.Hw.GpuName, _host.Hw.CpuName }.Where(n => n is not ("" or "GPU" or "CPU")));
    string ReportError => _reportError!.IsChecked == true ? _reportLast : "";

    void OpenReport()
    {
        bool open = _reportForm!.Visibility != Visibility.Visible;
        _reportForm.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _reportOpen!.Content = open ? Tr("سكّر") : Tr("اكتب بلاغ");
        if (!open) return;
        _reportLast = Report.LastError(ReportLog);
        _reportError!.Visibility = _reportLast == "" ? Visibility.Collapsed : Visibility.Visible;
        _reportCopy!.Content = Tr("انسخ البلاغ");
        ShowReport();
        _reportWords!.Focus();
    }

    void ShowReport()
    {
        string words = _reportWords!.Text.Trim();
        _reportAll = Report.Write(words, ReportPc, ReportError);
        _reportSaid!.Text = words;
        _reportSaid.FlowDirection = UiExt.DirectionOf(words);
        _reportSaid.Visibility = words == "" ? Visibility.Collapsed : Visibility.Visible;
        _reportRest!.Text = _reportAll[words.Length..].Replace("```", "").Trim();
        _reportRest.Margin = new Thickness(0, words == "" ? 0 : 10, 0, 0);
        _reportCopy!.Content = Tr("انسخ البلاغ");
    }

    void CopyReport()
    {
        try { Clipboard.SetDataObject(_reportAll, true); _reportCopy!.Content = Tr("✓ انتسخ"); }
        catch (System.Runtime.InteropServices.ExternalException) { _reportCopy!.Content = Tr("ما انتسخ، جرّب كمان مرة"); }
    }

    /// <summary>For --reporttest: uses the form as a person would.</summary>
    internal async Task ReportWalk(Action<string, bool, object?> Is, Action<FrameworkElement, string> shot)
    {
        string went = "";
        ReportGo = url => went = url;
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        shot(ReportBody, "closed");
        Click(_reportOpen!);
        await Task.Delay(300);
        Is("the form opens with the last error", _reportForm!.IsVisible && _reportAll.Contains("InvalidOperationException"), null);
        Is("nothing private in it", !new[] { "Users", "Documents", "192.168", "secret-place", "someone@", "AIzaSy" }.Any(_reportAll.Contains), null);
        _reportWords!.Text = Rtl ? "المروحة ما عم تسمع الكلام\nمن بعد ما فتحت اللعبة" : "The fan doesn't listen\nafter the game started";
        await Task.Delay(200);
        shot(ReportBody, "open");
        Click((Button)((StackPanel)_reportCopy!.Parent).Children[0]);
        Is("the page opens with it", went.StartsWith($"https://github.com/{Updater.Repo}/issues/new?title=") && Uri.UnescapeDataString(went).Contains(_reportWords.Text) && went.Length < 8000, went.Length);
        _reportError!.IsChecked = false; ShowReport();
        Is("without the error when it's switched off", !_reportAll.Contains("Exception"), null);
        _reportWords.Text = new string('ش', 1500); _reportError.IsChecked = true;
        Click((Button)((StackPanel)_reportCopy.Parent).Children[0]);
        Is("a very long one still fits the address", went.Length < 8000 && went.Contains("Vitrio"), went.Length);
        ReportLog = "nothing-here.log"; Click(_reportOpen!); Click(_reportOpen!);
        Is("no error, no switch", _reportError.Visibility == Visibility.Collapsed && !_reportAll.Contains("```"), null);
    }

    /// <summary>For --reporttest: what the search finds.</summary>
    internal string[] SearchFor(string text)
    {
        SearchBox.Text = text;
        var found = SearchResults.Children.OfType<Button>().Select(b => ((DockPanel)b.Content).Children.OfType<TextBlock>().Last().Text).ToArray();
        SearchBox.Text = "";
        return found;
    }
}
