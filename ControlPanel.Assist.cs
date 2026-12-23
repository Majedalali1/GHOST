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
        keyBox.Children.Add(H2(Tr("مفتاح جيميناي")));
        bool has = GameAssistant.HasKey(S);
        var state = new TextBlock
        {
            Text = has ? Tr("✓ في مفتاح محفوظ (مشفّر على هالجهاز، ما بيطلع لأي مكان غير Google).") : Tr("ما في مفتاح لسا."),
            Foreground = has ? (Brush)FindResource("Accent") : (Brush)FindResource("Warn"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -4, 0, 10),
        };
        keyBox.Children.Add(state);
        var pass = new PasswordBox { Height = 34, VerticalContentAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Padding = new Thickness(8, 0, 8, 0),
            Background = (Brush)FindResource("Card2"), Foreground = (Brush)FindResource("Text"), BorderBrush = (Brush)FindResource("Stroke") };
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        var save = new Button { Style = (Style)FindResource("Primary"), Content = Tr("احفظ وجرّب"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 6, 14, 6) };
        var row = new DockPanel();
        DockPanel.SetDock(save, Dock.Right);
        row.Children.Add(save);
        row.Children.Add(pass);
        keyBox.Children.Add(row);
        var btns = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var test = new Button { Style = (Style)FindResource("Btn"), Content = Tr("جرّب المفتاح المحفوظ"), Margin = new Thickness(0, 0, 8, 0), IsEnabled = has };
        var remove = new Button { Style = (Style)FindResource("Btn"), Content = Tr("امسح المفتاح"), IsEnabled = has };
        btns.Children.Add(test);
        btns.Children.Add(remove);
        keyBox.Children.Add(btns);
        keyBox.Children.Add(result);

        async void RunTest()
        {
            result.Visibility = Visibility.Visible;
            result.Foreground = (Brush)FindResource("Text");
            result.Text = Tr("عم يجرّب…");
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
            if (pass.Password.Trim().Length < 20) { result.Visibility = Visibility.Visible; result.Text = Tr("الصق المفتاح كامل (بيبلش عادة بـ AIza)."); result.Foreground = (Brush)FindResource("Warn"); return; }
            GameAssistant.SetKey(S, pass.Password);
            pass.Clear();
            state.Text = Tr("✓ في مفتاح محفوظ (مشفّر على هالجهاز، ما بيطلع لأي مكان غير Google).");
            state.Foreground = (Brush)FindResource("Accent");
            test.IsEnabled = remove.IsEnabled = true;
            RunTest();
        };
        test.Click += (_, _) => RunTest();
        remove.Click += (_, _) => { GameAssistant.SetKey(S, ""); BuildAssist(); };
        AssistPage.Children.Add(Card(keyBox));

        // How to get one
        var how = new StackPanel();
        how.Children.Add(H2(Tr("كيف بجيب مفتاح؟ (مجاني، دقيقتين)")));
        foreach (var step in new[]
        {
            Tr("1. افتح aistudio.google.com وفوت بحسابك على Google."),
            Tr("2. اكبس «Get API key» ← «Create API key»."),
            Tr("3. انسخ المفتاح (بيبلش بـ AIza…) والصقه فوق واكبس «احفظ وجرّب»."),
        })
            how.Children.Add(new TextBlock { Text = step, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
        var open = new Button { Style = (Style)FindResource("Btn"), Content = Tr("افتح AI Studio"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        open.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("https://aistudio.google.com/apikey") { UseShellExecute = true })?.Dispose(); } catch { } };
        how.Children.Add(open);
        how.Children.Add(new TextBlock
        {
            Text = Tr("كل واحد بيحط مفتاحه: إذا عطيت البرنامج لحدا، أسئلته بتنحسب على حده المجاني هو. بالخطة المجانية Google بتستعمل اللي بينبعت لتحسين خدماتها، فالبرنامج بيبعت صورة نافذة اللعبة بس."),
            Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
        });
        AssistPage.Children.Add(Card(how));

        // Behaviour
        var beh = new StackPanel();
        beh.Children.Add(H2(Tr("كيف يجاوب")));
        beh.Children.Add(new TextBlock { Text = Tr("قديش يحرقلك:"), Margin = new Thickness(0, 0, 0, 6) });
        var spoil = new UniformGrid { Columns = 3, Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (id, name) in new[] { ("hint", Tr("تلميح بس")), ("explain", Tr("شرح")), ("full", Tr("الحل كامل")) })
        {
            var level = id;
            var rb = SegButton(name, "aispoilp", S.AiSpoiler == id, () => { S.AiSpoiler = level; S.Save(); });
            spoil.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }
        beh.Children.Add(spoil);
        var auto = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.AiAutoAsk, Margin = new Thickness(0, 14, 0, 0) };
        var al = new StackPanel();
        al.Children.Add(new TextBlock { Text = Tr("اسأل لحاله «شو لازم اعمل هون؟» لما اكبس الاختصار"), FontWeight = FontWeights.SemiBold });
        al.Children.Add(new TextBlock { Text = Tr("بلا ما تحتاج الماوس بنص اللعب. طفيه إذا بدك تختار السؤال بنفسك."), Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap });
        auto.Content = al;
        auto.Click += (_, _) => { S.AiAutoAsk = auto.IsChecked == true; S.Save(); };
        beh.Children.Add(auto);

        var model = AssistantWindow.ModelPicker(S);
        model.Margin = new Thickness(0, 14, 0, 0);
        beh.Children.Add(model);
        AssistPage.Children.Add(Card(beh));

        var rings = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = S.AiMarkGame, Margin = new Thickness(0, 14, 0, 0) };
        var rl = new StackPanel();
        rl.Children.Add(new TextBlock { Text = Tr("ارسم الدائرة فوق اللعبة نفسها"), FontWeight = FontWeights.SemiBold });
        rl.Children.Add(new TextBlock { Text = Tr("لما يدلّك على مكان، بتطلع الدائرة 7 ثواني فوق اللعبة كمان، مو بس بالشات. مضبوطة طالما ما حرّكت الكاميرا أو الخريطة."), Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap });
        rings.Content = rl;
        rings.Click += (_, _) => { S.AiMarkGame = rings.IsChecked == true; S.Save(); };
        beh.Children.Insert(beh.Children.IndexOf(model), rings);

        var chats = new StackPanel();
        AssistPage.Children.Insert(has ? 0 : AssistPage.Children.Count, Card(chats)); // first, once it's set up
        _ = FillChats(chats);

        // Performance / how it works
        var perf = new StackPanel();
        perf.Children.Add(H2(Tr("على الأداء")));
        perf.Children.Add(new TextBlock
        {
            Text = Tr("ما بيشتغل شي بالخلفية: لا موديل على كرتك ولا شي عم يراقب. لما تكبس الاختصار بياخد صورة وحدة (أجزاء من الثانية)، والتفكير كله على سيرفرات Google. لما تسكّر اللوحة بيفضى الرام، والمحادثة بتضل محفوظة عالهارد.\n\nبيدوّر بويكي اللعبة على Fandom بأسئلة البوس والألغاز والأغراض، أو إذا طلبت منه. باقي الأسئلة بيجاوبها دغري ليكون أسرع.\n\nإذا اللعبة على Fullscreen حصري الصورة بتطلع سودا: خليها Borderless."),
            Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap,
        });
        if (S.AiWikis.Count > 0)
            perf.Children.Add(new TextBlock { Text = Tr("الويكيات اللي لقاها: ") + string.Join(Tr("، "), S.AiWikis.Values.Distinct()), Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FlowDirection = FlowDirection.LeftToRight });
        AssistPage.Children.Add(Card(perf));

        _loading = was;
    }

    /// <summary>The saved conversations, one row per game. This is the only place they can be deleted.</summary>
    async Task FillChats(StackPanel box)
    {
        List<AiChatInfo> all;
        try { all = await Task.Run(AiChats.List); } catch { all = new(); }
        box.Children.Clear();
        box.Children.Add(H2(Tr("المحادثات المحفوظة")));
        box.Children.Add(new TextBlock
        {
            Text = all.Count == 0 ? Tr("لسا ما في محادثات. أول ما تسأل المساعد بلعبة، بتنحفظ هون باسمها.")
                : Tf($"كل لعبة إلها محادثتها، وبيتذكرها لما ترجع. ما بتنحذف إلا إذا حذفتها من هون. المجموع {SaveBackups.Size(all.Sum(c => c.Size))}."),
            Style = (Style)FindResource("DimText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -4, 0, 8),
        });
        foreach (var c in all)
        {
            var info = c;
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var del = new Button { Style = (Style)FindResource("Btn"), Content = Tr("احذف"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var see = new Button { Style = (Style)FindResource("Btn"), Content = Tr("افتح"), Padding = new Thickness(12, 5, 12, 5), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(del, Dock.Right);
            DockPanel.SetDock(see, Dock.Right);
            row.Children.Add(del);
            row.Children.Add(see);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = info.Game, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = Tf($"{info.Questions} سؤال  ·  آخر مرة {info.Last:yyyy/MM/dd}  ·  {SaveBackups.Size(info.Size)}"), Style = (Style)FindResource("DimText") });
            row.Children.Add(text);
            see.Click += (_, _) => _host.OpenAssistantChat(info.Dir);
            del.Click += async (_, _) =>
            {
                if (MessageBox.Show(this, Tf($"رح تنحذف كل محادثة «{info.Game}» مع صورها نهائياً، وما بترجع. كمّل؟"), "Vitrio", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                try { _host.DeleteAssistantChat(info.Dir); }
                catch (Exception ex) { MessageBox.Show(this, Tr("ما زبط الحذف: ") + ex.Message, "Vitrio"); }
                await FillChats(box);
            };
            box.Children.Add(row);
        }
    }
}
