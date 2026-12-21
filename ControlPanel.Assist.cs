using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace GameHUD;

/// <summary>The assistant's page: the Gemini key, how to get one, and how it behaves.</summary>
public partial class ControlPanel
{
    void BuildAssist()
    {
        AssistPage.Children.Clear();
        bool was = _loading;
        _loading = true;

        // The key
        var keyBox = new StackPanel();
        keyBox.Children.Add(H2("مفتاح جيميناي"));
        bool has = GameAssistant.HasKey(S);
        var state = new TextBlock
        {
            Text = has ? "✓ في مفتاح محفوظ (مشفّر على هالجهاز، ما بيطلع لأي مكان غير Google)." : "ما في مفتاح لسا.",
            Foreground = has ? (Brush)FindResource("Accent") : (Brush)FindResource("Warn"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -4, 0, 10),
        };
        keyBox.Children.Add(state);
        var pass = new PasswordBox { Height = 34, VerticalContentAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Padding = new Thickness(8, 0, 8, 0),
            Background = (Brush)FindResource("Card2"), Foreground = (Brush)FindResource("Text"), BorderBrush = (Brush)FindResource("Stroke") };
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        var save = new Button { Style = (Style)FindResource("Primary"), Content = "احفظ وجرّب", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 6, 14, 6) };
        var row = new DockPanel();
        DockPanel.SetDock(save, Dock.Right);
        row.Children.Add(save);
        row.Children.Add(pass);
        keyBox.Children.Add(row);
        var btns = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var test = new Button { Style = (Style)FindResource("Btn"), Content = "جرّب المفتاح المحفوظ", Margin = new Thickness(0, 0, 8, 0), IsEnabled = has };
        var remove = new Button { Style = (Style)FindResource("Btn"), Content = "امسح المفتاح", IsEnabled = has };
        btns.Children.Add(test);
        btns.Children.Add(remove);
        keyBox.Children.Add(btns);
        keyBox.Children.Add(result);

        async void RunTest()
        {
            result.Visibility = Visibility.Visible;
            result.Foreground = (Brush)FindResource("Text");
            result.Text = "عم يجرّب…";
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                string r = await Task.Run(() => GameAssistant.Test(S, cts.Token));
                result.Text = r;
                result.Foreground = (Brush)FindResource("Accent");
            }
            catch (Exception ex)
            {
                result.Text = "✗ " + ex.Message;
                result.Foreground = (Brush)FindResource("Danger");
            }
        }
        save.Click += (_, _) =>
        {
            if (pass.Password.Trim().Length < 20) { result.Visibility = Visibility.Visible; result.Text = "الصق المفتاح كامل (بيبلش عادة بـ AIza)."; result.Foreground = (Brush)FindResource("Warn"); return; }
            GameAssistant.SetKey(S, pass.Password);
            pass.Clear();
            state.Text = "✓ في مفتاح محفوظ (مشفّر على هالجهاز، ما بيطلع لأي مكان غير Google).";
            state.Foreground = (Brush)FindResource("Accent");
            test.IsEnabled = remove.IsEnabled = true;
            RunTest();
        };
        test.Click += (_, _) => RunTest();
        remove.Click += (_, _) => { GameAssistant.SetKey(S, ""); BuildAssist(); };
        AssistPage.Children.Add(Card(keyBox));

        // How to get one
        var how = new StackPanel();
        how.Children.Add(H2("كيف بجيب مفتاح؟ (مجاني، دقيقتين)"));
        foreach (var step in new[]
        {
            "1. افتح aistudio.google.com وفوت بحسابك على Google.",
            "2. اكبس «Get API key» ← «Create API key».",
            "3. انسخ المفتاح (بيبلش بـ AIza…) والصقه فوق واكبس «احفظ وجرّب».",
        })
            how.Children.Add(new TextBlock { Text = step, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
        var open = new Button { Style = (Style)FindResource("Btn"), Content = "افتح AI Studio", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        open.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("https://aistudio.google.com/apikey") { UseShellExecute = true })?.Dispose(); } catch { } };
        how.Children.Add(open);
        how.Children.Add(new TextBlock
        {
            Text = "كل واحد بيحط مفتاحه: إذا عطيت البرنامج لحدا، أسئلته بتنحسب على حده المجاني هو. بالخطة المجانية Google بتستعمل اللي بينبعت لتحسين خدماتها، فالبرنامج بيبعت صورة نافذة اللعبة بس.",
            Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
        });
        AssistPage.Children.Add(Card(how));

        // Behaviour
        var beh = new StackPanel();
        beh.Children.Add(H2("كيف يجاوب"));
        beh.Children.Add(new TextBlock { Text = "قديش يحرقلك:", Margin = new Thickness(0, 0, 0, 6) });
        var spoil = new UniformGrid { Columns = 3, Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (id, name) in new[] { ("hint", "تلميح بس"), ("explain", "شرح"), ("full", "الحل كامل") })
        {
            var level = id;
            var rb = SegButton(name, "aispoilp", S.AiSpoiler == id, () => { S.AiSpoiler = level; S.Save(); });
            spoil.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = new CornerRadius(8), Margin = new Thickness(2), Child = rb });
        }
        beh.Children.Add(spoil);
        var auto = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.AiAutoAsk, Margin = new Thickness(0, 14, 0, 0) };
        var al = new StackPanel();
        al.Children.Add(new TextBlock { Text = "اسأل لحاله «شو لازم اعمل هون؟» لما اكبس الاختصار", FontWeight = FontWeights.SemiBold });
        al.Children.Add(new TextBlock { Text = "بلا ما تحتاج الماوس بنص اللعب. طفيه إذا بدك تختار السؤال بنفسك.", Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap });
        auto.Content = al;
        auto.Click += (_, _) => { S.AiAutoAsk = auto.IsChecked == true; S.Save(); };
        beh.Children.Add(auto);

        beh.Children.Add(new TextBlock { Text = "الموديل:", Margin = new Thickness(0, 14, 0, 6) });
        var model = new TextBox { Text = S.AiModel, Width = 260, HorizontalAlignment = HorizontalAlignment.Left, FlowDirection = FlowDirection.LeftToRight };
        model.LostFocus += (_, _) => { S.AiModel = string.IsNullOrWhiteSpace(model.Text) ? GameAssistant.DefaultModel : model.Text.Trim(); S.Save(); };
        beh.Children.Add(model);
        beh.Children.Add(new TextBlock { Text = $"الأساسي {GameAssistant.DefaultModel} (مجاني وسريع). إذا ما اشتغل، البرنامج بيجرّب لحاله موديلات Flash الأقدم.", Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        AssistPage.Children.Add(Card(beh));

        // Performance / how it works
        var perf = new StackPanel();
        perf.Children.Add(H2("على الأداء"));
        perf.Children.Add(new TextBlock
        {
            Text = "ما بيشتغل شي بالخلفية: لا موديل على كرتك ولا شي عم يراقب. لما تكبس الاختصار بياخد صورة وحدة (أجزاء من الثانية)، والتفكير كله على سيرفرات Google. لما تسكّر اللوحة بينمسح كل شي من الذاكرة.\n\nبيدوّر لحاله بويكي اللعبة على Fandom إذا احتاج معلومات (بوس، لغز، مكان).\n\nإذا اللعبة على Fullscreen حصري الصورة بتطلع سودا: خليها Borderless.",
            Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap,
        });
        if (S.AiWikis.Count > 0)
            perf.Children.Add(new TextBlock { Text = "الويكيات اللي لقاها: " + string.Join("، ", S.AiWikis.Values.Distinct()), Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FlowDirection = FlowDirection.LeftToRight });
        AssistPage.Children.Add(Card(perf));

        _loading = was;
    }
}
