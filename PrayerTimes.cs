using System.Globalization;
using System.Text.Json.Serialization;

namespace GameHUD;

/// <summary>A place that prayer times are worked out for.</summary>
public sealed class PrayerCity
{
    public string Name { get; set; } = "";
    /// <summary>What tells it from others of the same name: its region and country.</summary>
    public string Region { get; set; } = "";
    /// <summary>The country's two letters: each has its own way of working the times out.</summary>
    public string Country { get; set; } = "";
    public double Lat { get; set; }
    public double Lng { get; set; }
    /// <summary>Metres above the sea.</summary>
    public double Height { get; set; }
    /// <summary>Its time zone ("Asia/Damascus"), so the times are right even when the PC's clock is set to another place.</summary>
    public string Zone { get; set; } = "";

    [JsonIgnore] public string Full => Join(Name, Region);
    /// <summary>With the comma of their own letters, whatever the program's language.</summary>
    public static string Join(params string[] parts) => string.Join(parts.Any(p => p.Any(ch => ch is >= '\u0600' and <= '\u06FF')) ? "، " : ", ", parts.Where(p => p != ""));

    public static PrayerCity Daraa() => new() { Name = Tr("درعا"), Region = Tr("سوريا"), Country = "SY", Lat = 32.6189, Lng = 36.1021, Height = 435, Zone = "Asia/Damascus" };
}

public sealed class PrayerSettings
{
    /// <summary>None: no times and no reminders.</summary>
    public PrayerCity? City { get; set; }
    /// <summary>One of PrayerTimes.Ways, or "" for the one its country uses.</summary>
    public string Way { get; set; } = "";
    /// <summary>When Asr begins: 1 = a shadow of the thing's own length, 2 = of twice that (Hanafi), 0 = as in its country.</summary>
    public int Asr { get; set; }
    /// <summary>Minutes added to each time, to follow the mosque nearby.</summary>
    public int[] Shift { get; set; } = new int[6];

    public PrayerSettings Clean()
    {
        if (City is { } c && !(Math.Abs(c.Lat) <= 90 && Math.Abs(c.Lng) <= 180 && double.IsFinite(c.Height))) City = null;
        if (PrayerTimes.Ways.All(w => w.Id != Way)) Way = "";
        if (Asr is not (1 or 2)) Asr = 0;
        Shift = Shift is { Length: 6 } ? Shift.Select(m => Math.Clamp(m, -PrayerTimes.MaxShift, PrayerTimes.MaxShift)).ToArray() : new int[6];
        return this;
    }
}

/// <summary>
/// Prayer times for any place, worked out offline from the sun's position (the standard astronomical method). Fajr and Isha begin at
/// an angle of the sun below the horizon that each country's authority has settled on, or a number of minutes after sunset.
/// </summary>
public static class PrayerTimes
{
    /// <summary>
    /// One authority's way. Fajr and Isha: degrees below the horizon; IshaAfter: minutes after Maghrib instead; Dusk: degrees for
    /// Maghrib where sunset isn't enough; Add: the minutes its own timetables add to each time.
    /// </summary>
    public sealed record Way(string Id, string Name, double Fajr, double Isha, double IshaAfter = 0, double Dusk = 0, int[]? Add = null);

    public static readonly Way[] Ways =
    {
        // The minute after sunset is what Daraa's timetables have.
        new("syria", Tr("سوريا"), 18.5, 0, 90, Add: new[] { 0, 0, 0, 0, 1, 1 }),
        new("makkah", Tr("السعودية (أم القرى)"), 18.5, 0, 90),
        new("egypt", Tr("مصر"), 19.5, 17.5),
        new("jordan", Tr("الأردن وفلسطين"), 18, 18, Add: new[] { 0, 0, 0, 0, 5, 0 }),
        new("emirates", Tr("الإمارات"), 18.2, 18.2, Add: new[] { 0, -3, 3, 2, 3, 0 }),
        new("kuwait", Tr("الكويت"), 18, 17.5),
        new("qatar", Tr("قطر"), 18, 0, 90),
        new("gulf", Tr("البحرين وعُمان"), 19.5, 0, 90),
        new("morocco", Tr("المملكة المغربية"), 19, 17, Add: new[] { 0, 0, 5, 0, 5, 0 }),
        new("algeria", Tr("الجزائر"), 18, 17),
        new("tunisia", Tr("تونس"), 18, 18),
        new("turkey", Tr("تركيا (ديانت)"), 18, 17, Add: new[] { 0, -7, 5, 4, 7, 0 }),
        new("tehran", Tr("إيران"), 17.7, 14, Dusk: 4.5),
        new("karachi", Tr("باكستان والهند"), 18, 18),
        new("malaysia", Tr("ماليزيا"), 18, 18, Add: new[] { 2, -1, 3, 2, 2, 2 }),
        new("asia", Tr("إندونيسيا وسنغافورة"), 20, 18),
        new("russia", Tr("روسيا"), 16, 15),
        new("france", Tr("فرنسا"), 12, 12),
        new("portugal", Tr("البرتغال"), 18, 0, 77, Add: new[] { 0, 0, 5, 0, 3, 3 }),
        new("america", Tr("أمريكا الشمالية"), 15, 15),
        new("world", Tr("رابطة العالم الإسلامي"), 18, 17),
    };

    static string WayOf(string country) => country switch
    {
        "SY" => "syria", "SA" or "YE" => "makkah", "EG" or "SD" or "LY" or "LB" => "egypt", "JO" or "PS" or "IL" => "jordan", "AE" => "emirates", "KW" => "kuwait",
        "QA" => "qatar", "BH" or "OM" => "gulf", "MA" => "morocco", "DZ" => "algeria", "TN" => "tunisia", "TR" => "turkey", "IR" => "tehran",
        "PK" or "IN" or "BD" or "AF" => "karachi", "MY" => "malaysia", "ID" or "SG" or "BN" => "asia", "RU" => "russia", "FR" => "france", "PT" => "portugal",
        "US" or "CA" => "america", _ => "world",
    };

    public const int MaxShift = 30;
    public static readonly string[] Names = { Tr("الفجر"), Tr("الشروق"), Tr("الظهر"), Tr("العصر"), Tr("المغرب"), Tr("العشاء") };
    /// <summary>The five prayers (index 1 is sunrise, not a prayer).</summary>
    public static readonly int[] Prayers = { 0, 2, 3, 4, 5 };

    static PrayerSettings _set = new();
    static TimeZoneInfo _zone = TimeZoneInfo.Local;
    static Way _way = Ways[^1];

    /// <summary>The settings to follow; again after each change to them.</summary>
    public static void Use(PrayerSettings set)
    {
        _set = set;
        _way = Auto(set.City);
        if (Ways.FirstOrDefault(w => w.Id == set.Way) is { } own) _way = own;
        _zone = TimeZoneInfo.Local;
        if (set.City is { Zone.Length: > 0 } c && TimeZoneInfo.TryFindSystemTimeZoneById(c.Zone, out var z)) _zone = z;
    }

    public static bool Ready => _set.City != null;
    public static string City => _set.City?.Name ?? "";
    public static Way Current => _way;
    public static Way Auto(PrayerCity? c) { string id = WayOf(c?.Country ?? ""); return Ways.First(w => w.Id == id); }
    public static int AsrOf(PrayerCity? c) => c?.Country is "PK" or "IN" or "BD" or "AF" or "UZ" or "TJ" or "KG" ? 2 : 1;

    // Syria and Jordan stopped changing their clocks in 2022; a Windows that hasn't been updated since would still do it.
    static double ZoneHours(DateTime local) => _set.City?.Zone is "Asia/Damascus" or "Asia/Amman" ? 3 : _zone.GetUtcOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified)).TotalHours;

    /// <summary>The city's own clock.</summary>
    public static DateTime Now => Clock(DateTime.UtcNow);
    static DateTime Clock(DateTime utc) => _set.City?.Zone is "Asia/Damascus" or "Asia/Amman" ? utc.AddHours(3) : TimeZoneInfo.ConvertTimeFromUtc(utc, _zone);

    /// <summary>Fajr, sunrise, Dhuhr, Asr, Maghrib, Isha of a day in the city, on its clock. In a northern summer Isha may be after midnight.</summary>
    public static DateTime[] For(DateTime date)
    {
        var c = _set.City ?? throw new InvalidOperationException("no city");
        date = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified);
        // The clock at noon: the change to or from summer time comes in the night, before Fajr or after Isha.
        double zone = ZoneHours(date.AddHours(12));
        var h = Hours(date, c.Lat, c.Lng, zone, c.Country == "SY" ? c.Height : 0, _way, _set.Asr > 0 ? _set.Asr : AsrOf(c))
            // The sun doesn't rise or doesn't set there that day: the times of the nearest latitude where the day has all its parts (48.5°).
            ?? Hours(date, Math.CopySign(48.5, c.Lat), c.Lng, zone, 0, _way, _set.Asr > 0 ? _set.Asr : AsrOf(c))!;
        return h.Select((x, i) => date.AddMinutes(Math.Round(x * 60) + _set.Shift[i])).ToArray();
    }

    /// <summary>Every prayer from yesterday to tomorrow. Day: the date it belongs to.</summary>
    static IEnumerable<(int Index, DateTime At, DateTime Day)> Around(DateTime now)
    {
        for (int d = -1; d <= 1; d++)
        {
            var day = now.Date.AddDays(d);
            var t = For(day);
            foreach (int i in Prayers) yield return (i, t[i], day);
        }
    }

    /// <summary>The next prayer from now, and the one before it.</summary>
    public static (int Index, DateTime At, DateTime Day) Next() { var now = Now; return Around(now).First(p => p.At > now); }
    public static DateTime Last() { var now = Now; return Around(now).Last(p => p.At <= now).At; }

    /// <summary>The prayers that are close: from ten minutes before to five after.</summary>
    static IEnumerable<(int Index, DateTime At, DateTime Day)> Near(DateTime now) => Around(now).Where(p => (p.At - now).TotalMinutes is > -5 and <= 10);

    /// <summary>The reminders to give now, each once: Left is the minutes to go, 0 when it's time. "said" remembers what was given.</summary>
    public static List<(int Index, DateTime At, int Left)> Due(DateTime now, HashSet<string> said)
    {
        var due = new List<(int, DateTime, int)>();
        var near = Near(now).ToList();
        if (near.Count == 0) { if (said.Count > 40) said.Clear(); return due; } // days ago; never while one is close, or it would be given again
        foreach (var (i, at, date) in near)
        {
            string id = date.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture) + "-" + i;
            double left = (at - now).TotalMinutes;
            if (left > 0) { if (said.Add(id + "-soon")) due.Add((i, at, (int)Math.Ceiling(left))); }
            else if (said.Add(id + "-now")) { said.Add(id + "-soon"); due.Add((i, at, 0)); }
        }
        return due;
    }

    /// <summary>Null where the sun doesn't rise or doesn't set that day.</summary>
    static double[]? Hours(DateTime date, double lat, double lng, double zone, double height, Way way, int asr)
    {
        // Near the date line a place can keep the date of the other side: count its longitude from there.
        lng += 360 * Math.Round((zone * 15 - lng) / 360);
        double jd = Julian(date.Year, date.Month, date.Day) - lng / 360;
        double horizon = 0.833 + 0.0347 * Math.Sqrt(Math.Max(0, height)); // from higher up the sun is seen a little longer

        // Start from rough guesses (hours), then refine once with the results.
        double[] t = { 5, 6, 12, 13, 18, 18 };
        for (int pass = 0; pass < 2; pass++)
        {
            var p = t.Select((h, i) => (double.IsNaN(h) ? i < 2 ? 5 : 18 : h) / 24).ToArray();
            t = new[]
            {
                SunAngleTime(jd, lat, way.Fajr, p[0], true),
                SunAngleTime(jd, lat, horizon, p[1], true),
                MidDay(jd, p[2]),
                AsrTime(jd, lat, asr, p[3]),
                SunAngleTime(jd, lat, horizon, p[4], false),
                SunAngleTime(jd, lat, way.Isha, p[5], false),
            };
        }
        if (double.IsNaN(t[1]) || double.IsNaN(t[4]) || double.IsNaN(t[3])) return null;

        // Where the night never gets dark enough, dawn and nightfall are a share of the night: the angle's sixtieths of it.
        double night = 24 - (t[4] - t[1]);
        if (!(t[1] - t[0] <= way.Fajr / 60 * night)) t[0] = t[1] - way.Fajr / 60 * night;
        if (!(t[5] - t[4] <= way.Isha / 60 * night)) t[5] = t[4] + way.Isha / 60 * night;

        if (way.Dusk > 0 && SunAngleTime(jd, lat, way.Dusk, t[4] / 24, false) is var dusk && !double.IsNaN(dusk)) t[4] = dusk;
        // In Ramadan Umm al-Qura leaves two hours after Maghrib.
        if (way.IshaAfter > 0) t[5] = t[4] + (way.Id == "makkah" && Ramadan(date) ? 120 : way.IshaAfter) / 60;

        for (int i = 0; i < t.Length; i++) t[i] += zone - lng / 15 + (way.Add?[i] ?? 0) / 60.0;   // solar time → the clock
        return t;
    }

    static bool Ramadan(DateTime date)
    {
        try { return new UmAlQuraCalendar().GetMonth(date) == 9; }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    // ---- sun position (accurate to about a minute, which is all prayer times need) ----

    /// <summary>When the sun is that far below the horizon, or NaN if it never is.</summary>
    static double SunAngleTime(double jd, double lat, double angle, double t, bool beforeNoon)
    {
        var (decl, _) = Sun(jd + t);
        double noon = MidDay(jd, t);
        double cos = (-Sin(angle) - Sin(decl) * Sin(lat)) / (Cos(decl) * Cos(lat));
        if (!(Math.Abs(cos) <= 1)) return double.NaN;
        double h = Acos(cos) / 15;
        return noon + (beforeNoon ? -h : h);
    }

    static double AsrTime(double jd, double lat, double factor, double t)
    {
        var (decl, _) = Sun(jd + t);
        double angle = -Acot(factor + Tan(Math.Abs(lat - decl)));
        return SunAngleTime(jd, lat, angle, t, false);
    }

    static double MidDay(double jd, double t) => FixHour(12 - Sun(jd + t).Eqt);

    static (double Decl, double Eqt) Sun(double jd)
    {
        double d = jd - 2451545.0;
        double g = FixAngle(357.529 + 0.98560028 * d);
        double q = FixAngle(280.459 + 0.98564736 * d);
        double l = FixAngle(q + 1.915 * Sin(g) + 0.020 * Sin(2 * g));
        double e = 23.439 - 0.00000036 * d;
        double ra = Atan2(Cos(e) * Sin(l), Cos(l)) / 15;
        return (Asin(Sin(e) * Sin(l)), q / 15 - FixHour(ra));
    }

    static double Julian(int y, int m, int d)
    {
        if (m <= 2) { y--; m += 12; }
        double a = Math.Floor(y / 100.0), b = 2 - a + Math.Floor(a / 4);
        return Math.Floor(365.25 * (y + 4716)) + Math.Floor(30.6001 * (m + 1)) + d + b - 1524.5;
    }

    const double Rad = Math.PI / 180;
    static double Sin(double deg) => Math.Sin(deg * Rad);
    static double Cos(double deg) => Math.Cos(deg * Rad);
    static double Tan(double deg) => Math.Tan(deg * Rad);
    static double Asin(double x) => Math.Asin(x) / Rad;
    static double Acos(double x) => Math.Acos(x) / Rad;
    static double Acot(double x) => Math.Atan(1 / x) / Rad;
    static double Atan2(double y, double x) => Math.Atan2(y, x) / Rad;
    static double FixAngle(double a) => a - 360 * Math.Floor(a / 360);
    static double FixHour(double a) => a - 24 * Math.Floor(a / 24);
}
