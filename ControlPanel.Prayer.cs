using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace GameHUD;

/// <summary>Prayer times on the Alerts page: today's, the city they're for, and how they're worked out.</summary>
public partial class ControlPanel
{
    UniformGrid? _prayTimes;
    StackPanel? _prayFind, _prayHits, _prayWays;
    TextBlock? _prayCity, _prayAbout, _prayNote;
    Button? _prayChange, _prayMore;
    TextBox? _prayName;
    CancellationTokenSource? _praySearch;

    /// <summary>The times of today; the rest of the card is made once, so that what's being typed stays.</summary>
    void BuildPrayer()
    {
        if (_prayTimes == null) MakePrayer();
        _prayTimes!.Children.Clear();
        _prayTimes.Visibility = PrayerTimes.Ready ? Visibility.Visible : Visibility.Collapsed;
        if (!PrayerTimes.Ready) return;
        var next = PrayerTimes.Next();
        var times = PrayerTimes.For(PrayerTimes.Now.Date);
        for (int i = 0; i < times.Length; i++)
        {
            bool isNext = i == next.Index && times[i] == next.At;
            var sp = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            sp.Children.Add(new TextBlock { Text = PrayerTimes.Names[i], FontSize = 12, Foreground = isNext ? (Brush)FindResource("Accent") : (Brush)FindResource("Dim") });
            sp.Children.Add(new TextBlock { Text = times[i].ToString("h:mm"), FontSize = 17, FontWeight = isNext ? FontWeights.Bold : FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = NumSide, Foreground = isNext ? (Brush)FindResource("Accent") : (Brush)FindResource("Text") });
            _prayTimes.Children.Add(sp);
        }
    }

    void MakePrayer()
    {
        PrayerBox.Children.Clear();
        PrayerBox.Children.Add(H2(Tr("🕌 مواقيت الصلاة")));

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        _prayChange = new Button { Style = (Style)FindResource("Btn"), Content = Tr("غيّر المدينة"), Padding = new Thickness(12, 4, 12, 4), VerticalAlignment = VerticalAlignment.Center };
        _prayChange.Click += (_, _) => { _prayFind!.Visibility = _prayFind.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; if (_prayFind.Visibility == Visibility.Visible) _prayName!.Focus(); };
        DockPanel.SetDock(_prayChange, Dock.Right);
        top.Children.Add(_prayChange);
        _prayCity = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        top.Children.Add(_prayCity);
        PrayerBox.Children.Add(top);

        PrayerBox.Children.Add(_prayTimes = new UniformGrid { Columns = 6, Margin = new Thickness(0, 0, 0, 10) });

        // the city
        _prayFind = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var line = new DockPanel();
        var here = new Button { Style = (Style)FindResource("Btn"), Content = Tr("📍 حدّد موقعي"), Margin = new Thickness(8, 0, 0, 0) };
        here.Click += (_, _) => FindHere();
        DockPanel.SetDock(here, Dock.Right);
        line.Children.Add(here);
        var go = new Button { Style = (Style)FindResource("Primary"), Content = Tr("ابحث"), Margin = new Thickness(8, 0, 0, 0) };
        go.Click += (_, _) => FindCity();
        DockPanel.SetDock(go, Dock.Right);
        line.Children.Add(go);
        _prayName = new TextBox { FlowDirection = Dir, MaxLength = 80 };
        System.Windows.Automation.AutomationProperties.SetName(_prayName, Tr("اسم المدينة"));
        _prayName.KeyDown += (_, e) => { if (e.Key == Key.Enter) FindCity(); };
        line.Children.Add(_prayName);
        _prayFind.Children.Add(line);
        _prayNote = new TextBlock { Style = (Style)FindResource("DimText"), Margin = new Thickness(0, 8, 0, 0) };
        _prayFind.Children.Add(_prayNote);
        _prayFind.Children.Add(_prayHits = new StackPanel { Margin = new Thickness(0, 4, 0, 0) });
        PrayerBox.Children.Add(_prayFind);

        _prayAbout = new TextBlock { Style = (Style)FindResource("DimText") };
        PrayerBox.Children.Add(_prayAbout);

        // how
        _prayMore = new Button { Style = (Style)FindResource("Btn"), Content = Tr("طريقة الحساب وفرق الدقايق"), Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left };
        _prayMore.Click += (_, _) => { _prayWays!.Visibility = _prayWays.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; };
        PrayerBox.Children.Add(_prayMore);
        PrayerBox.Children.Add(_prayWays = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) });
        ShowPrayer();
    }

    /// <summary>What depends on the city and the way.</summary>
    void ShowPrayer()
    {
        var p = S.Prayer!;
        bool has = p.City != null;
        _prayCity!.Text = p.City?.Full ?? Tr("ما في مدينة لسا");
        _prayChange!.Visibility = _prayMore!.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        _prayFind!.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        _prayHits!.Children.Clear();
        _prayNote!.Text = Tr("اكتب اسم مدينتك بأي لغة، أو إحداثياتها من الخرايط. النت لازم بس وقت تختارها، والحساب كله على جهازك. الأسماء من GeoNames وOpen-Meteo.");
        _prayAbout!.Text = has
            ? Tf($"تنبيه قبل كل صلاة بـ10 دقايق، وتنبيه وقت الأذان: بالشريط (حتى لو مخفي أو التنبيهات مطفية) وجنب الساعة. طريقة الحساب: {PrayerTimes.Current.Name}.")
            : Tr("اختار مدينتك بيطلعلك مواقيتها، وبيجيك تنبيه قبل كل صلاة ووقت الأذان. بلا مدينة ما في تنبيهات صلاة.");
        if (!has) { _prayWays!.Visibility = Visibility.Collapsed; return; }

        _prayWays!.Children.Clear();
        TextBlock Head(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, _prayWays.Children.Count > 0 ? 14 : 0, 0, 6) };
        _prayWays.Children.Add(Head(Tr("طريقة الحساب")));
        var ways = new WrapPanel { Margin = new Thickness(-2, 0, 0, 0) };
        void Way(string id, string name)
        {
            var rb = SegButton(name, "prayway", p.Way == id, () => { p.Way = id; PrayerChanged(); });
            rb.Padding = new Thickness(10, 6, 10, 6);
            ways.Children.Add(new Border { Background = (Brush)FindResource("Card2"), CornerRadius = (CornerRadius)FindResource("RoundGroup"), Margin = new Thickness(2), Child = rb });
        }
        Way("", Tf($"تلقائي حسب البلد: {PrayerTimes.Auto(p.City).Name}"));
        foreach (var w in PrayerTimes.Ways) Way(w.Id, w.Name);
        _prayWays.Children.Add(ways);

        _prayWays.Children.Add(Head(Tr("العصر")));
        int asr = p.Asr > 0 ? p.Asr : PrayerTimes.AsrOf(p.City);
        var two = new StackPanel { Orientation = Orientation.Horizontal };
        two.Children.Add(SegButton(Tr("الجمهور (الظل قد الشي)"), "prayasr", asr == 1, () => { p.Asr = 1; PrayerChanged(); }));
        two.Children.Add(SegButton(Tr("الحنفي (الظل قد الشي مرتين)"), "prayasr", asr == 2, () => { p.Asr = 2; PrayerChanged(); }));
        _prayWays.Children.Add(new Border { Style = (Style)FindResource("SegGroup"), Child = two, HorizontalAlignment = HorizontalAlignment.Left });

        _prayWays.Children.Add(Head(Tr("زيد أو نقّص دقايق لتطابق مسجدك")));
        var shifts = new UniformGrid { Columns = 6 };
        for (int k = 0; k < 6; k++)
        {
            int i = k;
            var box = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            box.Children.Add(new TextBlock { Text = PrayerTimes.Names[i], Style = (Style)FindResource("DimText") });
            var row = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = NumSide, Margin = new Thickness(0, 4, 0, 0) };
            var value = new TextBlock { MinWidth = 26, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Text = Signed(p.Shift[i]) };
            Button Step(string sign, int by, string what)
            {
                var b = new Button { Style = (Style)FindResource("Btn"), Content = sign, Width = 28, Height = 28, Padding = new Thickness(0), ToolTip = what };
                System.Windows.Automation.AutomationProperties.SetName(b, what);
                b.Click += (_, _) =>
                {
                    p.Shift[i] = Math.Clamp(p.Shift[i] + by, -PrayerTimes.MaxShift, PrayerTimes.MaxShift);
                    value.Text = Signed(p.Shift[i]);
                    PrayerChanged(again: false);
                };
                return b;
            }
            row.Children.Add(Step("−", -1, Tf($"{PrayerTimes.Names[i]}: دقيقة أبكر")));
            row.Children.Add(value);
            row.Children.Add(Step("+", 1, Tf($"{PrayerTimes.Names[i]}: دقيقة بعد")));
            box.Children.Add(row);
            shifts.Children.Add(box);
        }
        _prayWays.Children.Add(shifts);

        var off = new Button { Style = (Style)FindResource("Btn"), Content = Tr("شيل المدينة ووقّف تنبيهات الصلاة"), Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left };
        off.Click += (_, _) => SetCity(null);
        _prayWays.Children.Add(off);
    }

    static string Signed(int m) => m > 0 ? "+" + m : m < 0 ? "−" + -m : "0";

    void PrayerChanged(bool again = true)
    {
        _host.PrayerChanged(false);
        if (again) ShowPrayer();
        BuildPrayer();
    }

    void SetCity(PrayerCity? city)
    {
        _praySearch?.Cancel();
        S.Prayer!.City = city;
        // What was set for the last city's timetable isn't for this one.
        S.Prayer.Way = ""; S.Prayer.Asr = 0; S.Prayer.Shift = new int[6];
        _host.PrayerChanged(true);
        _prayName!.Text = "";
        ShowPrayer();
        BuildPrayer();
    }

    void Offer(IEnumerable<PrayerCity> cities)
    {
        _prayHits!.Children.Clear();
        foreach (var c in cities)
        {
            var b = new Button { Style = (Style)FindResource("Btn"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0), Content = new TextBlock { Text = c.Full, FlowDirection = UiExt.DirectionOf(c.Full), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 520 } };
            b.Click += (_, _) => SetCity(c);
            _prayHits.Children.Add(b);
        }
    }

    async void FindCity()
    {
        string name = _prayName!.Text.Trim();
        if (name.Length < 2) { _prayName.Focus(); return; }
        await Look(async ct =>
        {
            var found = await Places.Search(name, ct);
            ct.ThrowIfCancellationRequested();
            Offer(found);
            return found.Count > 0 ? Tr("اختار مدينتك:") : Tr("ما لقيتها. جرّب اسمها بالإنكليزي، أو أقرب مدينة إلها، أو إحداثياتها من الخرايط.");
        });
    }

    async void FindHere() => await Look(async ct =>
    {
        var found = await Places.Here(ct);
        ct.ThrowIfCancellationRequested();
        if (found.City == null) return Tr("ما قدرت أعرف موقعك. اكتب مدينتك بإيدك.");
        if (found.Elsewhere) return Tf($"النت عندك طالع من {found.City.Full}، بس ساعة جهازك على توقيت غير. يمكن الـVPN شغّال، فاكتب مدينتك بإيدك.");
        Offer(new[] { found.City });
        return found.Sure ? Tr("ويندوز بيقول إنك هون. اكبس عليها إذا صح:") : Tr("حسب النت إنت قريب من هون. اكبس عليها إذا صح، أو اكتب مدينتك:");
    });

    /// <summary>One search at a time: a new one ends the one before.</summary>
    async Task Look(Func<CancellationToken, Task<string>> search)
    {
        _praySearch?.Cancel();
        var mine = _praySearch = new CancellationTokenSource();
        _prayHits!.Children.Clear();
        _prayNote!.Text = Tr("عم دوّر…");
        string say;
        try { say = await search(mine.Token); }
        catch (OperationCanceledException) when (mine.IsCancellationRequested) { return; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { say = Tr("ما قدرت أوصل للنت. جرّب بعد شوي."); }
        if (_praySearch == mine) _prayNote.Text = say;
    }
}
