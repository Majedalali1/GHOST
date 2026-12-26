using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace GameHUD;

/// <summary>One desktop widget: what it shows, how it looks and where it sits.</summary>
public sealed class WidgetConfig
{
    public string Id { get; set; } = NewId();
    public string Kind { get; set; } = "Dashboard";
    public bool Enabled { get; set; } = true;
    /// <summary>Glass, Solid, Neon, Minimal (no card) or Light.</summary>
    public string Style { get; set; } = "Glass";
    public string Accent { get; set; } = "#A78BFA";
    public string TextColor { get; set; } = "#ECEEF2";
    public string Background { get; set; } = "#0F1115";
    public double Opacity { get; set; } = 0.72;
    public double Scale { get; set; } = 1.0;
    public double Radius { get; set; } = 16;
    public string Font { get; set; } = "Segoe UI Variable Display";
    public bool Clock24 { get; set; }
    public bool Seconds { get; set; }
    public bool Hijri { get; set; } = true;
    /// <summary>Numbers turn orange / red when hot or full.</summary>
    public bool HeatColors { get; set; } = true;
    public bool Shadow { get; set; } = true;
    /// <summary>Can't be dragged by accident.</summary>
    public bool Locked { get; set; }
    public List<string> Items { get; set; } = new();
    public double? Left { get; set; }
    public double? Top { get; set; }

    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    public static WidgetConfig Create(string kind)
    {
        var k = WidgetKinds.Get(kind);
        return new WidgetConfig { Kind = k.Id, Items = new(k.DefaultItems) };
    }

    public WidgetConfig Copy()
    {
        var c = (WidgetConfig)MemberwiseClone();
        c.Id = NewId();
        c.Items = new(Items);
        c.Left = Left + 30; c.Top = Top + 30;
        return c;
    }

    public bool Has(string item) => Items.Contains(item);
}

public sealed record WidgetData(HwSnapshot Hw, NetSnapshot Net, BatteryInfo[] Batteries, DownloadInfo? Download);

public static class WidgetKinds
{
    public sealed record Kind(string Id, string Name, string Desc, string Icon, string[] Items, string[] DefaultItems);

    public static readonly Kind[] All =
    {
        new("Dashboard", Tr("لوحة كاملة"), Tr("الساعة والصلاة والحرارة والبطاريات بكرت واحد"), "\uE80A",
            new[] { "date", "prayer", "gpu", "cpu", "ram", "vram", "net", "battery", "download" },
            new[] { "date", "prayer", "gpu", "cpu", "ram", "net", "battery", "download" }),
        new("Clock", Tr("ساعة"), Tr("ساعة كبيرة مع التاريخ الميلادي والهجري"), "\uE823",
            new[] { "date", "prayer" }, new[] { "date" }),
        new("Prayer", Tr("مواقيت الصلاة"), Tr("الصلوات الخمس بتوقيت مدينتك مع العد التنازلي"), "\uE706",
            Array.Empty<string>(), Array.Empty<string>()),
        new("Gauges", Tr("عدّادات"), Tr("دوائر للكرت والمعالج والرام"), "\uEC4A",
            new[] { "gpu", "cpu", "ram", "vram" }, new[] { "gpu", "cpu", "ram" }),
        new("Bars", Tr("أشرطة"), Tr("أشرطة الحمل والحرارة تحت بعض"), "\uE9D2",
            new[] { "gpu", "cpu", "ram", "vram", "fan", "power", "net" }, new[] { "gpu", "cpu", "ram", "vram", "net" }),
        new("Network", Tr("الشبكة"), Tr("رسم البينغ وسرعة التنزيل والرفع"), "\uE774",
            Array.Empty<string>(), Array.Empty<string>()),
        new("Batteries", Tr("البطاريات"), Tr("شحن الفارة واليد والسماعة"), "\uE83F",
            Array.Empty<string>(), Array.Empty<string>()),
        new("Pill", Tr("شريط رفيع"), Tr("سطر واحد فيه أهم الأرقام"), "\uE8C4",
            new[] { "time", "prayer", "gpu", "cpu", "ram", "net", "battery" }, new[] { "time", "prayer", "gpu", "cpu", "net" }),
    };

    public static Kind Get(string id) => All.FirstOrDefault(k => k.Id == id) ?? All[0];

    public static readonly Dictionary<string, string> ItemNames = new()
    {
        ["time"] = Tr("الساعة"), ["date"] = Tr("التاريخ"), ["prayer"] = Tr("الصلاة الجاية"), ["gpu"] = Tr("كرت الشاشة"),
        ["cpu"] = Tr("المعالج"), ["ram"] = Tr("الرام"), ["vram"] = Tr("ذاكرة الكرت"), ["net"] = Tr("النت والبينغ"),
        ["fan"] = Tr("مروحة الكرت"), ["power"] = Tr("استهلاك الكرت"), ["battery"] = Tr("البطاريات"), ["download"] = Tr("التنزيلات"),
    };

    public static readonly (string Id, string Name)[] Styles =
        { ("Glass", Tr("زجاجي")), ("Solid", Tr("سادة")), ("Neon", Tr("نيون")), ("Minimal", Tr("بلا خلفية")), ("Light", Tr("فاتح")) };

    public static readonly (string Name, string Hex)[] Accents =
    {
        (Tr("بنفسجي"), "#A78BFA"), (Tr("سماوي"), "#22D3EE"), (Tr("أخضر"), "#34D399"), (Tr("أحمر"), "#F43F5E"),
        (Tr("برتقالي"), "#FB923C"), (Tr("ذهبي"), "#FBBF24"), (Tr("وردي"), "#F472B6"), (Tr("أبيض"), "#F8FAFC"),
    };

    public static readonly (string Family, string Name)[] Fonts =
    {
        ("Segoe UI Variable Display", Tr("عادي")), ("Bahnschrift", Tr("عريض")), ("Cascadia Mono, Consolas", Tr("تقني")), ("Segoe UI Light", Tr("رفيع")),
    };
}

/// <summary>The drawn content of a widget (used on the desktop and as the live preview in the panel).</summary>
public sealed class WidgetView : Grid
{
    public WidgetConfig Config { get; private set; }
    readonly List<Action<WidgetData>> _up = new();
    readonly List<double> _down = new();
    WidgetData? _last;
    Brush _text = Brushes.White, _dim = Brushes.Gray, _faint = Brushes.Gray, _track = Brushes.Gray, _accent = Brushes.Violet;
    static readonly Brush Hot = Frozen("#F43F5E"), Warm = Frozen("#F59E0B");
    static readonly CultureInfo HijriCulture = MakeHijri();

    public WidgetView(WidgetConfig c)
    {
        Config = c;
        Build();
    }

    public void Rebuild(WidgetConfig c)
    {
        Config = c;
        Build();
        if (_last != null) Update(_last);
    }

    public void Update(WidgetData d)
    {
        _last = d;
        _down.Add(d.Net.DownBps);
        if (_down.Count > 60) _down.RemoveAt(0);
        foreach (var u in _up)
            try { u(d); } catch { }
    }

    // ---------- frame ----------

    void Build()
    {
        Children.Clear();
        _up.Clear();
        var c = Config;
        bool light = c.Style == "Light";
        var text = Col(c.TextColor, light ? "#1F2937" : "#ECEEF2");
        _text = Frozen(text);
        _dim = Frozen(Color.FromArgb(0x99, text.R, text.G, text.B));
        _faint = Frozen(Color.FromArgb(0x22, text.R, text.G, text.B));
        _track = Frozen(Color.FromArgb(0x1C, text.R, text.G, text.B));
        _accent = Frozen(Col(c.Accent, "#A78BFA"));

        FlowDirection = Dir;
        Margin = new Thickness(18);
        TextElement.SetFontFamily(this, new FontFamily(c.Font + ", Segoe UI"));
        TextElement.SetForeground(this, _text);
        LayoutTransform = new ScaleTransform(Math.Clamp(c.Scale, 0.5, 2.5), Math.Clamp(c.Scale, 0.5, 2.5));
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        var radius = new CornerRadius(Math.Clamp(c.Radius, 0, 40));
        if (c.Style != "Minimal")
        {
            var bgc = Col(c.Background, light ? "#F8FAFC" : "#0F1115");
            byte a = (byte)Math.Round(255 * Math.Clamp(c.Opacity, 0, 1));
            var card = new Border
            {
                CornerRadius = radius,
                Background = new SolidColorBrush(Color.FromArgb(a, bgc.R, bgc.G, bgc.B)),
                BorderThickness = new Thickness(c.Style == "Neon" ? 1.5 : 1),
                BorderBrush = c.Style == "Neon" ? _accent
                    : light ? new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0))
                    : new SolidColorBrush(Color.FromArgb(c.Style == "Glass" ? (byte)0x30 : (byte)0x1C, 255, 255, 255)),
            };
            if (c.Style == "Neon")
                card.Effect = new DropShadowEffect { Color = ((SolidColorBrush)_accent).Color, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.85 };
            else if (c.Shadow)
                card.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 26, ShadowDepth = 5, Direction = 270, Opacity = light ? 0.25 : 0.5 };
            Children.Add(card);
            if (c.Style is "Glass" or "Light")
                Children.Add(new Border
                {
                    CornerRadius = radius,
                    Margin = new Thickness(1),
                    IsHitTestVisible = false,
                    Background = new LinearGradientBrush(Color.FromArgb(light ? (byte)0x40 : (byte)0x16, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new Point(0, 0), new Point(0, 0.6)),
                });
        }

        var content = Config.Kind switch
        {
            "Clock" => Clock(),
            "Prayer" => Prayer(),
            "Gauges" => Gauges(),
            "Bars" => Bars(),
            "Network" => Network(),
            "Batteries" => Batteries(),
            "Pill" => Pill(),
            _ => Dashboard(),
        };
        var holder = new Border
        {
            Padding = c.Kind == "Pill" ? new Thickness(16, 9, 16, 9) : c.Style == "Minimal" ? new Thickness(6) : new Thickness(20, 16, 20, 18),
            Child = content,
        };
        if (c.Style == "Minimal")
            holder.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 8, ShadowDepth = 1, Opacity = 0.9 };
        Children.Add(holder);
    }

    // ---------- kinds ----------

    UIElement Dashboard()
    {
        var c = Config;
        var p = new StackPanel { Width = 256 };

        var head = new DockPanel { LastChildFill = false };
        var time = T(42, weight: FontWeights.Light, ltr: true);
        var ampm = T(14, _dim); ampm.Margin = new Thickness(6, 0, 0, 8); ampm.VerticalAlignment = VerticalAlignment.Bottom;
        var timeRow = new StackPanel { Orientation = Orientation.Horizontal };
        timeRow.Children.Add(time); timeRow.Children.Add(ampm);
        head.Children.Add(timeRow);
        p.Children.Add(head);
        _up.Add(_ => { var n = DateTime.Now; time.Text = Time(n); ampm.Text = AmPm(n); });

        if (c.Has("date")) AddDates(p, 12, HorizontalAlignment.Left);

        if (c.Has("prayer") && PrayerShown)
        {
            p.Children.Add(Sep());
            p.Children.Add(PrayerBlock());
        }

        var stats = new StackPanel();
        void Stat(string key, string label, Func<WidgetData, (string val, double? frac, Brush? heat)> read)
        {
            if (!c.Has(key)) return;
            var (val, setBar) = StatRow(stats, label, true);
            _up.Add(d =>
            {
                var (v, f, h) = read(d);
                val.Text = v;
                val.Foreground = h ?? _text;
                setBar(f ?? 0, h ?? _accent);
            });
        }
        Stat("gpu", Tr("كرت"), d => (TempLoad(d.Hw.GpuTemp, d.Hw.GpuLoad), d.Hw.GpuLoad / 100, Heat(d.Hw.GpuTemp, 75, 83)));
        Stat("cpu", Tr("معالج"), d => (TempLoad(d.Hw.CpuTemp, d.Hw.CpuLoad), d.Hw.CpuLoad / 100, Heat(d.Hw.CpuTemp, 80, 90)));
        Stat("ram", Tr("رام"), d => (d.Hw.RamTotalGB > 0 ? $"{d.Hw.RamUsedGB:0.0} / {d.Hw.RamTotalGB:0} GB" : "—", d.Hw.RamLoad / 100.0, Full(d.Hw.RamLoad)));
        Stat("vram", Tr("ذاكرة الكرت"), d => (Vram(d.Hw), VramFrac(d.Hw), Full(VramFrac(d.Hw) * 100)));
        Stat("net", Tr("نت"), d => ((d.Net.PingMs is double ping ? $"{ping:0} ms" : "—") + $"  ↓ {Speed(d.Net.DownBps)}",
            d.Net.PingMs is double q ? Math.Min(1, q / 200) : 0, d.Net.PingMs is double r ? (r >= 150 ? Hot : r >= 80 ? Warm : null) : null));
        if (stats.Children.Count > 0) { p.Children.Add(Sep()); p.Children.Add(stats); }

        if (c.Has("battery"))
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            p.Children.Add(chips);
            _up.Add(d =>
            {
                chips.Children.Clear();
                foreach (var b in d.Batteries.Take(4))
                {
                    var chip = new Border { Background = _track, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(0, 0, 6, 6) };
                    var t = T(12, ltr: b.Pct != null); t.Text = $"{b.Icon} {b.Text}"; t.ToolTip = b.Name;
                    t.Foreground = BatBrush(b) ?? _text;
                    chip.Child = t;
                    chips.Children.Add(chip);
                }
                chips.Visibility = chips.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            });
        }

        if (c.Has("download")) p.Children.Add(DownloadBlock());
        return p;
    }

    UIElement Clock()
    {
        var c = Config;
        var p = new StackPanel { MinWidth = 240 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight };
        var time = T(64, weight: FontWeights.Light, ltr: true);
        var sec = T(22, _accent, ltr: true); sec.VerticalAlignment = VerticalAlignment.Bottom; sec.Margin = new Thickness(4, 0, 0, 14);
        var ampm = T(16, _dim); ampm.VerticalAlignment = VerticalAlignment.Bottom; ampm.Margin = new Thickness(8, 0, 0, 16);
        if (Rtl) { ampm.Margin = new Thickness(0, 0, 8, 16); row.Children.Add(ampm); }
        row.Children.Add(time); row.Children.Add(sec);
        if (!Rtl) row.Children.Add(ampm);
        p.Children.Add(row);
        _up.Add(_ =>
        {
            var n = DateTime.Now;
            time.Text = n.ToString(c.Clock24 ? "HH:mm" : "h:mm", CultureInfo.InvariantCulture);
            sec.Text = c.Seconds ? n.ToString(":ss", CultureInfo.InvariantCulture) : "";
            sec.Visibility = c.Seconds ? Visibility.Visible : Visibility.Collapsed;
            ampm.Text = AmPm(n);
        });
        if (c.Has("date"))
        {
            var day = T(15, _accent, FontWeights.SemiBold); day.HorizontalAlignment = HorizontalAlignment.Center; day.Margin = new Thickness(0, -4, 0, 0);
            var date = T(13, _dim); date.HorizontalAlignment = HorizontalAlignment.Center;
            var hijri = T(13, _dim); hijri.HorizontalAlignment = HorizontalAlignment.Center;
            p.Children.Add(day); p.Children.Add(date);
            if (c.Hijri) p.Children.Add(hijri);
            _up.Add(_ =>
            {
                var n = DateTime.Now;
                day.Text = n.ToString("dddd", Dates);
                date.Text = n.ToString("d MMMM yyyy", Dates);
                hijri.Text = Hijri(n, true);
            });
        }
        if (c.Has("prayer") && PrayerShown)
        {
            var pr = T(13); pr.HorizontalAlignment = HorizontalAlignment.Center; pr.Margin = new Thickness(0, 10, 0, 0);
            p.Children.Add(pr);
            _up.Add(_ => pr.Text = NextPrayer(out string said) is { } left ? Tf($"🕌 {said} بعد {left}") : NoCity);
        }
        return p;
    }

    static string NoCity => Tr("🕌 اختار مدينتك");
    /// <summary>In the widgets that show more than prayers: the reminder to choose a city is only for those who use the program in Arabic.</summary>
    static bool PrayerShown => PrayerTimes.Ready || Rtl;

    /// <summary>How long until the next prayer, or null when no city was chosen.</summary>
    static string? NextPrayer(out string name)
    {
        name = "";
        if (!PrayerTimes.Ready) return null;
        var (i, at, _) = PrayerTimes.Next();
        name = PrayerTimes.Names[i];
        return Wait(at - PrayerTimes.Now);
    }

    UIElement Prayer()
    {
        var p = new StackPanel { Width = 236 };
        var head = new DockPanel();
        var city = T(11, _dim); city.MaxWidth = 110; city.TextTrimming = TextTrimming.CharacterEllipsis; DockPanel.SetDock(city, Dock.Right); city.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(city);
        var title = T(15, weight: FontWeights.SemiBold); title.Text = Tr("🕌 مواقيت الصلاة");
        head.Children.Add(title);
        p.Children.Add(head);
        if (Config.Hijri)
        {
            var hijri = T(11, _dim); hijri.Margin = new Thickness(0, 2, 0, 0);
            p.Children.Add(hijri);
            _up.Add(_ => hijri.Text = DateTime.Now.ToString("dddd d MMMM", Dates) + " · " + Hijri(DateTime.Now, false));
        }

        var rows = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var cells = new List<(Border bg, TextBlock name, TextBlock time, TextBlock left)>();
        for (int i = 0; i < 6; i++)
        {
            var bg = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(-10, 0, -10, 1) };
            var d = new DockPanel();
            var time = T(13, ltr: true); DockPanel.SetDock(time, Dock.Right);
            var left = T(11); DockPanel.SetDock(left, Dock.Right); left.Margin = new Thickness(0, 1, 10, 0); left.VerticalAlignment = VerticalAlignment.Center;
            var name = T(13); name.Text = PrayerTimes.Names[i];
            d.Children.Add(time); d.Children.Add(left); d.Children.Add(name);
            bg.Child = d;
            rows.Children.Add(bg);
            cells.Add((bg, name, time, left));
        }
        p.Children.Add(rows);
        var none = T(13, _dim); none.Text = Tr("اختار مدينتك من صفحة «التنبيهات»."); none.TextWrapping = TextWrapping.Wrap; none.Margin = new Thickness(0, 10, 0, 0);
        p.Children.Add(none);
        var (bar, setBar) = Bar(3);
        bar.Margin = new Thickness(0, 10, 0, 0);
        p.Children.Add(bar);

        _up.Add(_ =>
        {
            city.Text = PrayerTimes.City;
            rows.Visibility = bar.Visibility = PrayerTimes.Ready ? Visibility.Visible : Visibility.Collapsed;
            none.Visibility = PrayerTimes.Ready ? Visibility.Collapsed : Visibility.Visible;
            if (!PrayerTimes.Ready) return;
            var now = PrayerTimes.Now;
            var (next, at, day) = PrayerTimes.Next();
            bool tomorrow = day > now.Date; // after Isha: show tomorrow's times
            var t = PrayerTimes.For(day);
            for (int i = 0; i < 6; i++)
            {
                var (bg, name, time, left) = cells[i];
                bool isNext = i == next;
                bool sunrise = i == 1;
                time.Text = t[i].ToString("h:mm", CultureInfo.InvariantCulture);
                bg.Background = isNext ? Tint(_accent, 0x30) : Brushes.Transparent;
                name.FontWeight = time.FontWeight = isNext ? FontWeights.SemiBold : FontWeights.Normal;
                var fg = isNext ? _text : sunrise || (t[i] < now && !tomorrow) ? _dim : _text;
                name.Foreground = time.Foreground = fg;
                left.Text = isNext ? Wait(at - now) : "";
                left.Foreground = _accent;
            }
            // How far between the last prayer and the next one.
            var prev = PrayerTimes.Last();
            double span = (at - prev).TotalSeconds;
            setBar(span > 0 ? (now - prev).TotalSeconds / span : 0, _accent);
        });
        return p;
    }

    UIElement Gauges()
    {
        var c = Config;
        var row = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight };
        void Gauge(string key, string label, Func<WidgetData, (string big, string small, double frac, Brush? heat)> read)
        {
            if (!c.Has(key)) return;
            const double S = 86, W = 7;
            var g = new Grid { Width = S, Height = S };
            var track = new Path { Stroke = _track, StrokeThickness = W, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Data = Arc(S, W, 1) };
            var arc = new Path { Stroke = _accent, StrokeThickness = W, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            var big = T(20, weight: FontWeights.SemiBold, ltr: true); big.HorizontalAlignment = HorizontalAlignment.Center;
            var small = T(11, _dim, ltr: true); small.HorizontalAlignment = HorizontalAlignment.Center;
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
            mid.Children.Add(big); mid.Children.Add(small);
            g.Children.Add(track); g.Children.Add(arc); g.Children.Add(mid);
            var name = T(12, _dim); name.Text = label; name.HorizontalAlignment = HorizontalAlignment.Center; name.Margin = new Thickness(0, -10, 0, 0);
            var cell = new StackPanel { Margin = new Thickness(row.Children.Count == 0 ? 0 : 12, 0, 0, 0) };
            cell.Children.Add(g); cell.Children.Add(name);
            row.Children.Add(cell);
            _up.Add(d =>
            {
                var (b, s, f, h) = read(d);
                big.Text = b; small.Text = s;
                arc.Data = Arc(S, W, f);
                arc.Stroke = h ?? _accent;
                big.Foreground = h ?? _text;
            });
        }
        Gauge("gpu", Tr("كرت الشاشة"), d => (Deg(d.Hw.GpuTemp), Pct(d.Hw.GpuLoad), (d.Hw.GpuLoad ?? 0) / 100, Heat(d.Hw.GpuTemp, 75, 83)));
        Gauge("cpu", Tr("المعالج"), d => (Deg(d.Hw.CpuTemp), Pct(d.Hw.CpuLoad), (d.Hw.CpuLoad ?? 0) / 100, Heat(d.Hw.CpuTemp, 80, 90)));
        Gauge("ram", Tr("الرام"), d => ($"{d.Hw.RamUsedGB:0.0}", "GB", d.Hw.RamLoad / 100.0, Full(d.Hw.RamLoad)));
        Gauge("vram", Tr("ذاكرة الكرت"), d => (d.Hw.VramUsedMB is float u ? $"{u / 1024:0.0}" : "—", "GB", VramFrac(d.Hw), Full(VramFrac(d.Hw) * 100)));
        if (row.Children.Count == 0) { var t = T(12, _dim); t.Text = Tr("اختار شي يبين"); return t; }
        return row;
    }

    UIElement Bars()
    {
        var c = Config;
        var p = new StackPanel { Width = 250 };
        void Row(string key, string label, Func<WidgetData, (string val, double frac, Brush? heat)> read)
        {
            if (!c.Has(key)) return;
            var (val, set) = StatRow(p, label, true);
            _up.Add(d => { var (v, f, h) = read(d); val.Text = v; val.Foreground = h ?? _text; set(f, h ?? _accent); });
        }
        Row("gpu", Tr("كرت الشاشة"), d => (TempLoad(d.Hw.GpuTemp, d.Hw.GpuLoad), (d.Hw.GpuLoad ?? 0) / 100, Heat(d.Hw.GpuTemp, 75, 83)));
        Row("cpu", Tr("المعالج"), d => (TempLoad(d.Hw.CpuTemp, d.Hw.CpuLoad), (d.Hw.CpuLoad ?? 0) / 100, Heat(d.Hw.CpuTemp, 80, 90)));
        Row("ram", Tr("الرام"), d => ($"{d.Hw.RamUsedGB:0.0} / {d.Hw.RamTotalGB:0} GB", d.Hw.RamLoad / 100.0, Full(d.Hw.RamLoad)));
        Row("vram", Tr("ذاكرة الكرت"), d => (Vram(d.Hw), VramFrac(d.Hw), Full(VramFrac(d.Hw) * 100)));
        Row("fan", Tr("المروحة"), d => (d.Hw.GpuFanRpm is float r ? $"{r:0} rpm" : "—", (d.Hw.GpuFanPct ?? 0) / 100, null));
        Row("power", Tr("الاستهلاك"), d => (d.Hw.GpuPower is float w ? $"{w:0} W" : "—", (d.Hw.GpuPower ?? 0) / 300, null));
        Row("net", Tr("البينغ"), d => (d.Net.PingMs is double q ? $"{q:0} ms" : "—", d.Net.PingMs is double r ? Math.Min(1, r / 200) : 0,
            d.Net.PingMs is double s ? (s >= 150 ? Hot : s >= 80 ? Warm : null) : null));
        if (p.Children.Count == 0) { var t = T(12, _dim); t.Text = Tr("اختار شي يبين"); return t; }
        return p;
    }

    UIElement Network()
    {
        var p = new StackPanel { Width = 260 };
        var head = new DockPanel();
        var chip = new Border { Background = _track, CornerRadius = new CornerRadius(7), Padding = new Thickness(7, 2, 7, 3), VerticalAlignment = VerticalAlignment.Center };
        var chipText = T(11, _dim); chip.Child = chipText;
        DockPanel.SetDock(chip, Dock.Right);
        head.Children.Add(chip);
        var title = T(15, weight: FontWeights.SemiBold); title.Text = Tr("🌐 الشبكة");
        head.Children.Add(title);
        p.Children.Add(head);

        var bigRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var ping = T(34, weight: FontWeights.Light, ltr: true);
        var ms = T(13, _dim, ltr: true); ms.Text = "ms"; ms.VerticalAlignment = VerticalAlignment.Bottom; ms.Margin = new Thickness(5, 0, 5, 7);
        var jit = T(11, _dim); jit.VerticalAlignment = VerticalAlignment.Bottom; jit.Margin = new Thickness(8, 0, 0, 8);
        bigRow.Children.Add(ping); bigRow.Children.Add(ms); bigRow.Children.Add(jit);
        p.Children.Add(bigRow);

        const double GW = 260, GH = 56;
        var canvas = new Canvas { Width = GW, Height = GH, FlowDirection = FlowDirection.LeftToRight, ClipToBounds = true, Margin = new Thickness(0, 4, 0, 0) };
        var a = ((SolidColorBrush)_accent).Color;
        var area = new Polygon { Fill = new LinearGradientBrush(Color.FromArgb(0x55, a.R, a.G, a.B), Color.FromArgb(0, a.R, a.G, a.B), 90) };
        var line = new Polyline { Stroke = _accent, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
        var baseLine = new Line { X1 = 0, X2 = GW, Y1 = GH - 0.5, Y2 = GH - 0.5, Stroke = _faint, StrokeThickness = 1 };
        canvas.Children.Add(baseLine); canvas.Children.Add(area); canvas.Children.Add(line);
        p.Children.Add(canvas);

        var speeds = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var up = T(12, _dim, ltr: true); DockPanel.SetDock(up, Dock.Right);
        var down = T(12, ltr: true); down.HorizontalAlignment = HorizontalAlignment.Left; // the right edge, in Arabic order
        speeds.Children.Add(up); speeds.Children.Add(down);
        p.Children.Add(speeds);

        _up.Add(d =>
        {
            var n = d.Net;
            chipText.Text = n.Vpn != null ? "VPN" : n.Wifi ? "Wi-Fi" : Tr("سلكي");
            ping.Text = n.PingMs is double q ? $"{q:0}" : "—";
            ping.Foreground = n.PingMs is double r && Config.HeatColors ? (r >= 150 ? Hot : r >= 80 ? Warm : _text) : _text;
            jit.Text = Tf($"تذبذب {n.Jitter:0} · فقد {n.LossPct:0}%");
            down.Text = $"↓ {Speed(n.DownBps)}";
            up.Text = $"↑ {Speed(n.UpBps)}";
            var hist = n.Recent.ToList();
            if (hist.Count < 2) { line.Points = new(); area.Points = new(); return; }
            double max = Math.Max(60, hist.Max(v => v ?? 0) * 1.15);
            var pts = new PointCollection();
            for (int i = 0; i < hist.Count; i++)
            {
                double x = GW * i / (hist.Count - 1);
                double v = hist[i] ?? max; // a lost ping shows as a spike
                pts.Add(new Point(x, GH - 2 - (GH - 6) * Math.Min(1, v / max)));
            }
            line.Points = pts;
            var poly = new PointCollection(pts) { new Point(GW, GH), new Point(0, GH) };
            area.Points = poly;
        });
        return p;
    }

    UIElement Batteries()
    {
        var p = new StackPanel { Width = 230 };
        var title = T(15, weight: FontWeights.SemiBold); title.Text = Tr("🔋 البطاريات");
        p.Children.Add(title);
        var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        p.Children.Add(list);
        _up.Add(d =>
        {
            list.Children.Clear();
            if (d.Batteries.Length == 0)
            {
                var none = T(12, _dim); none.Text = Tr("ما في أجهزة لاسلكية شغّالة"); none.TextWrapping = TextWrapping.Wrap;
                list.Children.Add(none);
                return;
            }
            foreach (var b in d.Batteries.Take(6))
            {
                var (val, set) = StatRow(list, $"{b.Icon}  {b.Name}", true);
                val.Text = b.Text;
                val.FlowDirection = b.Pct != null ? FlowDirection.LeftToRight : Dir;
                var h = BatBrush(b);
                val.Foreground = h ?? _text;
                set(b.Approx / 100.0, h ?? _accent);
            }
        });
        return p;
    }

    UIElement Pill()
    {
        var c = Config;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        void Seg(string key, Func<WidgetData, (string label, string val, Brush? heat)> read, bool arabic = false)
        {
            if (!c.Has(key) || key == "prayer" && !PrayerShown) return;
            if (row.Children.Count > 0)
                row.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = _dim, Margin = new Thickness(11, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center });
            var l = T(12, _accent); l.Margin = new Thickness(0, 1, 6, 0); l.VerticalAlignment = VerticalAlignment.Center;
            var v = T(14, weight: FontWeights.SemiBold, ltr: !arabic); v.VerticalAlignment = VerticalAlignment.Center;
            var s = new StackPanel { Orientation = Orientation.Horizontal };
            s.Children.Add(l); s.Children.Add(v);
            row.Children.Add(s);
            _up.Add(d => { var (a, b, h) = read(d); l.Text = a; v.Text = b; v.Foreground = h ?? _text; l.Visibility = a == "" ? Visibility.Collapsed : Visibility.Visible; });
        }
        Seg("time", _ => { var n = DateTime.Now; return ("", Time(n) + (c.Clock24 ? "" : " " + AmPm(n)), null); }, arabic: true);
        Seg("prayer", _ => NextPrayer(out string said) is { } left ? (said, left, null) : ("", NoCity, null), arabic: true);
        Seg("gpu", d => ("GPU", Deg(d.Hw.GpuTemp), Heat(d.Hw.GpuTemp, 75, 83)));
        Seg("cpu", d => ("CPU", Deg(d.Hw.CpuTemp), Heat(d.Hw.CpuTemp, 80, 90)));
        Seg("ram", d => ("RAM", $"{d.Hw.RamLoad}%", Full(d.Hw.RamLoad)));
        Seg("net", d => ("PING", d.Net.PingMs is double q ? $"{q:0}" : "—", d.Net.PingMs is double r ? (r >= 150 ? Hot : r >= 80 ? Warm : null) : null));
        Seg("battery", d => d.Batteries.FirstOrDefault() is BatteryInfo b ? (b.Icon, b.Text, BatBrush(b)) : ("🔋", "—", null), arabic: false);
        if (row.Children.Count == 0) { var t = T(12, _dim); t.Text = Tr("اختار شي يبين"); return t; }
        return row;
    }

    // ---------- shared blocks ----------

    void AddDates(Panel p, double size, HorizontalAlignment align)
    {
        var date = T(size, _dim); date.HorizontalAlignment = align;
        p.Children.Add(date);
        var hijri = T(size, _dim); hijri.HorizontalAlignment = align;
        if (Config.Hijri) p.Children.Add(hijri);
        _up.Add(_ =>
        {
            var n = DateTime.Now;
            date.Text = n.ToString("dddd d MMMM yyyy", Dates);
            hijri.Text = Hijri(n, true);
        });
    }

    UIElement PrayerBlock()
    {
        var p = new StackPanel();
        var row = new DockPanel();
        var at = T(11, _dim); DockPanel.SetDock(at, Dock.Right); at.VerticalAlignment = VerticalAlignment.Center;
        var name = T(14, _accent, FontWeights.SemiBold);
        row.Children.Add(at); row.Children.Add(name);
        p.Children.Add(row);
        var (bar, set) = Bar(3);
        bar.Margin = new Thickness(0, 7, 0, 0);
        p.Children.Add(bar);
        _up.Add(_ =>
        {
            bar.Visibility = at.Visibility = PrayerTimes.Ready ? Visibility.Visible : Visibility.Collapsed;
            if (!PrayerTimes.Ready) { name.Text = NoCity; name.FontSize = 12; return; }
            name.FontSize = 14;
            var now = PrayerTimes.Now;
            var (i, t, _) = PrayerTimes.Next();
            name.Text = Tf($"🕌 {PrayerTimes.Names[i]} بعد {Wait(t - now)}");
            at.Text = Tf($"الأذان {t.ToString("h:mm", CultureInfo.InvariantCulture)}");
            var prev = PrayerTimes.Last();
            double span = (t - prev).TotalSeconds;
            set(span > 0 ? (now - prev).TotalSeconds / span : 0, _accent);
        });
        return p;
    }

    UIElement DownloadBlock()
    {
        var p = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var row = new DockPanel();
        var pct = T(12, _dim, ltr: true); DockPanel.SetDock(pct, Dock.Right);
        var title = T(12);
        row.Children.Add(pct); row.Children.Add(title);
        p.Children.Add(row);
        var (bar, set) = Bar(3);
        bar.Margin = new Thickness(0, 5, 0, 0);
        p.Children.Add(bar);
        _up.Add(d =>
        {
            var dl = d.Download;
            p.Visibility = dl == null ? Visibility.Collapsed : Visibility.Visible;
            if (dl == null) return;
            title.Text = $"⬇ {dl.Title ?? dl.Store}";
            pct.Text = (dl.Pct is double x ? $"{x:0}%  " : "") + Speed(dl.Bps);
            bar.Visibility = dl.Pct.HasValue ? Visibility.Visible : Visibility.Collapsed;
            set((dl.Pct ?? 0) / 100, _accent);
        });
        return p;
    }

    /// <summary>A label / value line with a slim bar under it.</summary>
    (TextBlock val, Action<double, Brush> setBar) StatRow(Panel parent, string label, bool withBar)
    {
        var box = new StackPanel { Margin = new Thickness(0, parent.Children.Count == 0 ? 0 : 9, 0, 0) };
        var row = new DockPanel();
        var val = T(13, ltr: true); DockPanel.SetDock(val, Dock.Right);
        var l = T(12, _dim); l.Text = label; l.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(val); row.Children.Add(l);
        box.Children.Add(row);
        Action<double, Brush> set = (_, _) => { };
        if (withBar)
        {
            var (bar, s) = Bar(4);
            bar.Margin = new Thickness(0, 5, 0, 0);
            box.Children.Add(bar);
            set = s;
        }
        parent.Children.Add(box);
        return (val, set);
    }

    /// <summary>A rounded progress bar that fills from the right (Arabic reading order).</summary>
    (Grid bar, Action<double, Brush> set) Bar(double height)
    {
        var g = new Grid { Height = height };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var track = new Border { CornerRadius = new CornerRadius(height / 2), Background = _track };
        Grid.SetColumnSpan(track, 2);
        var fill = new Border { CornerRadius = new CornerRadius(height / 2), Background = _accent };
        g.Children.Add(track); g.Children.Add(fill);
        void Set(double f, Brush b)
        {
            f = double.IsNaN(f) ? 0 : Math.Clamp(f, 0, 1);
            g.ColumnDefinitions[0].Width = new GridLength(Math.Max(f, 0.0001), GridUnitType.Star);
            g.ColumnDefinitions[1].Width = new GridLength(Math.Max(1 - f, 0.0001), GridUnitType.Star);
            fill.Background = b;
            fill.Visibility = f < 0.005 ? Visibility.Hidden : Visibility.Visible;
        }
        Set(0, _accent);
        return (g, Set);
    }

    Border Sep() => new() { Height = 1, Background = _faint, Margin = new Thickness(0, 12, 0, 12) };

    /// <summary>A 270° ring, open at the bottom, filled clockwise.</summary>
    static Geometry Arc(double size, double thick, double frac)
    {
        frac = double.IsNaN(frac) ? 0 : Math.Clamp(frac, 0, 1);
        double sweep = 270 * frac;
        if (sweep < 0.5) return Geometry.Empty;
        if (sweep > 269.9) sweep = 269.9;
        double r = (size - thick) / 2, c = size / 2;
        Point P(double deg) => new(c + r * Math.Cos(deg * Math.PI / 180), c + r * Math.Sin(deg * Math.PI / 180));
        var fig = new PathFigure { StartPoint = P(135), IsClosed = false, IsFilled = false };
        fig.Segments.Add(new ArcSegment(P(135 + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true));
        var g = new PathGeometry(new[] { fig });
        g.Freeze();
        return g;
    }

    // ---------- text & colors ----------

    TextBlock T(double size, Brush? fg = null, FontWeight? weight = null, bool ltr = false)
    {
        var t = new TextBlock { FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        if (fg != null) t.Foreground = fg;
        if (ltr) t.FlowDirection = FlowDirection.LeftToRight;
        return t;
    }

    Brush? Heat(float? t, float warm, float hot) => !Config.HeatColors || t == null ? null : t >= hot ? Hot : t >= warm ? Warm : null;
    Brush? Full(double pct) => !Config.HeatColors ? null : pct >= 90 ? Hot : pct >= 80 ? Warm : null;
    Brush? BatBrush(BatteryInfo b) => b.Charging ? null : b.Approx <= 15 ? Hot : b.Approx <= 30 ? Warm : null;

    string Time(DateTime t) => t.ToString(Config.Clock24 ? (Config.Seconds ? "HH:mm:ss" : "HH:mm") : (Config.Seconds ? "h:mm:ss" : "h:mm"), CultureInfo.InvariantCulture);
    string AmPm(DateTime t) => Config.Clock24 ? "" : t.Hour < 12 ? Tr("ص") : Tr("م");

    static string Wait(TimeSpan left) =>
        left.TotalHours >= 1 ? $"{(int)left.TotalHours}:{left.Minutes:00}" : Tf($"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} د");
    static string Deg(float? t) => t is float v ? $"{v:0}°" : "—";
    static string Pct(float? l) => l is float v ? $"{v:0}%" : "—";
    static string TempLoad(float? temp, float? load) => (temp is float t ? $"{t:0}°C" : "—") + "  ·  " + (load is float l ? $"{l:0}%" : "—");
    static string Vram(HwSnapshot h) => h.VramUsedMB is float u && h.VramTotalMB is float t && t > 0 ? $"{u / 1024:0.0} / {t / 1024:0} GB" : "—";
    static double VramFrac(HwSnapshot h) => h.VramUsedMB is float u && h.VramTotalMB is float t && t > 0 ? u / t : 0;

    public static string Speed(double bps)
    {
        double kb = bps / 1024;
        return kb >= 1024 ? $"{kb / 1024:0.0} MB/s" : $"{kb:0} KB/s";
    }

    static Brush Tint(Brush b, byte alpha)
    {
        var c = ((SolidColorBrush)b).Color;
        return Frozen(Color.FromArgb(alpha, c.R, c.G, c.B));
    }

    public static Color Col(string? hex, string fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex ?? fallback); }
        catch { return (Color)ColorConverter.ConvertFromString(fallback); }
    }

    static SolidColorBrush Frozen(string hex) => Frozen(Col(hex, "#FFFFFF"));
    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    static readonly string[] HijriMonths = { "Muharram", "Safar", "Rabi I", "Rabi II", "Jumada I", "Jumada II", "Rajab", "Shaban", "Ramadan", "Shawwal", "Dhul-Qadah", "Dhul-Hijjah" };

    /// <summary>The date in the Islamic calendar (Umm al-Qura), in the program's language.</summary>
    static string Hijri(DateTime t, bool year)
    {
        if (Rtl) return t.ToString(year ? "d MMMM yyyy" : "d MMMM", HijriCulture) + " هـ";
        var c = HijriCulture.DateTimeFormat.Calendar; // English has no such calendar of its own
        return $"{c.GetDayOfMonth(t)} {HijriMonths[c.GetMonth(t) - 1]}" + (year ? $" {c.GetYear(t)} AH" : "");
    }

    static CultureInfo MakeHijri()
    {
        var c = (CultureInfo)CultureInfo.GetCultureInfo("ar-SA").Clone();
        c.DateTimeFormat.Calendar = new UmAlQuraCalendar();
        return c;
    }
}

/// <summary>
/// A widget window that lives on the desktop (behind every window, survives Win+D).
/// Drag it to move it; double-click opens its settings.
/// </summary>
public sealed class DesktopWidget : Window
{
    readonly Settings _s;
    readonly Action<string> _edit;
    readonly WidgetView _view;
    public WidgetConfig Config => _view.Config;

    public DesktopWidget(WidgetConfig c, Settings s, int index, Action<string> edit)
    {
        _s = s;
        _edit = edit;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Vitrio widget";
        _view = new WidgetView(c);
        Content = _view;

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { _edit(Config.Id); return; }
            if (Config.Locked) return;
            try { DragMove(); } catch { }
            Config.Left = Math.Round(Left); Config.Top = Math.Round(Top);
            _s.Save();
        };
        Loaded += (_, _) => PlaceAtStart(index);
        SizeChanged += (_, _) => { if (IsLoaded) KeepOnScreen(); };
        SourceInitialized += (_, _) => PinToDesktop();
    }

    public void Update(WidgetData d) => _view.Update(d);

    /// <summary>Redraws it after its settings changed.</summary>
    public void Rebuild()
    {
        _view.Rebuild(Config);
        if (Config.Left is double l && Config.Top is double t) { Left = l; Top = t; }
        else PlaceAtStart(0);
    }

    void PlaceAtStart(int index)
    {
        var wa = SystemParameters.WorkArea;
        double left = Config.Left ?? wa.Right - ActualWidth - 8 - index * 30, top = Config.Top ?? wa.Top + 8 + index * 30;
        // Keep it on a screen if the monitor setup changed.
        var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!vs.Contains(new Point(left + 30, top + 30))) { left = wa.Right - ActualWidth - 8; top = wa.Top + 8; }
        Left = left; Top = top;
        if (Config.Left == null) { Config.Left = Math.Round(left); Config.Top = Math.Round(top); _s.Save(); }
    }

    /// <summary>After it grew (bigger size, more rows), pull it back so it doesn't hang off the screen.</summary>
    void KeepOnScreen()
    {
        var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        double l = Math.Min(Left, vs.Right - ActualWidth), t = Math.Min(Top, vs.Bottom - ActualHeight);
        l = Math.Max(l, vs.Left); t = Math.Max(t, vs.Top);
        if (Math.Abs(l - Left) > 0.5 || Math.Abs(t - Top) > 0.5) { Left = l; Top = t; }
    }

    // ---- stay on the desktop ----

    void PinToDesktop()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        // Not in Alt+Tab, never takes focus.
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)((long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        // Owned by the desktop window, so "show desktop" (Win+D) leaves it in place.
        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero) SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, progman);
        HwndSource.FromHwnd(hwnd)?.AddHook(KeepAtBottom);
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>Whatever asks to bring it forward, it stays behind the other windows.</summary>
    static IntPtr KeepAtBottom(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & SWP_NOZORDER) == 0)
            {
                pos.hwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        else if (msg == WM_MOUSEACTIVATE) { handled = true; return (IntPtr)MA_NOACTIVATE; }
        return IntPtr.Zero;
    }

    const int GWL_EXSTYLE = -20, GWLP_HWNDPARENT = -8;
    const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const int WM_WINDOWPOSCHANGING = 0x0046, WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
    const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    static readonly IntPtr HWND_BOTTOM = new(1);

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }

    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? name);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
