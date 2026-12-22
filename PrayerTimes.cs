namespace GameHUD;

/// <summary>
/// Prayer times for Daraa, Syria, worked out offline from the sun's position (the standard
/// astronomical method). Umm al-Qura settings: Fajr at 18.5° below the horizon, Isha 90 minutes
/// after Maghrib, Asr when a shadow equals its object's length plus its noon shadow (Shafi'i).
/// Syria is on UTC+3 all year, so times are given in Daraa time whatever the PC's clock zone is.
/// </summary>
public static class PrayerTimes
{
    const double Lat = 32.6189, Lng = 36.1021, Zone = 3;
    const double FajrAngle = 18.5, IshaAfterMaghrib = 90;
    // Daraa sits ~435 m up, so the sun clears the horizon a little earlier and sets a little later.
    static readonly double RiseSetAngle = 0.833 + 0.0347 * Math.Sqrt(435);

    public static readonly string[] Names = { Tr("الفجر"), Tr("الشروق"), Tr("الظهر"), Tr("العصر"), Tr("المغرب"), Tr("العشاء") };
    /// <summary>The five prayers (index 1 is sunrise, not a prayer).</summary>
    public static readonly int[] Prayers = { 0, 2, 3, 4, 5 };

    public static DateTime NowDaraa => DateTime.UtcNow.AddHours(Zone);

    /// <summary>Fajr, sunrise, Dhuhr, Asr, Maghrib, Isha on a Daraa date, in Daraa time.</summary>
    public static DateTime[] For(DateTime date)
    {
        double jd = Julian(date.Year, date.Month, date.Day) - Lng / (15 * 24.0);
        // Start from rough guesses (hours), then refine once with the results.
        double[] t = { 5, 6, 12, 13, 18, 18 };
        for (int pass = 0; pass < 2; pass++)
        {
            var p = t.Select(h => h / 24).ToArray();
            t = new[]
            {
                SunAngleTime(jd, FajrAngle, p[0], true),
                SunAngleTime(jd, RiseSetAngle, p[1], true),
                MidDay(jd, p[2]),
                AsrTime(jd, 1, p[3]),
                SunAngleTime(jd, RiseSetAngle, p[4], false),
                SunAngleTime(jd, RiseSetAngle, p[5], false),
            };
        }
        for (int i = 0; i < t.Length; i++) t[i] += Zone - Lng / 15;   // solar time → Daraa clock
        t[4] += 1 / 60.0;                       // one minute of caution after sunset, as Daraa timetables do
        t[5] = t[4] + IshaAfterMaghrib / 60;
        return t.Select(h => date.Date.AddMinutes(Math.Round(h * 60))).ToArray();
    }

    /// <summary>The next prayer from now (index into Names), and its time.</summary>
    public static (int Index, DateTime At) Next()
    {
        var now = NowDaraa;
        var today = For(now.Date);
        foreach (int i in Prayers) if (today[i] > now) return (i, today[i]);
        return (0, For(now.Date.AddDays(1))[0]);
    }

    // ---- sun position (accurate to about a minute, which is all prayer times need) ----

    static double SunAngleTime(double jd, double angle, double t, bool beforeNoon)
    {
        var (decl, _) = Sun(jd + t);
        double noon = MidDay(jd, t);
        double cos = (-Sin(angle) - Sin(decl) * Sin(Lat)) / (Cos(decl) * Cos(Lat));
        double h = Acos(Math.Clamp(cos, -1, 1)) / 15;
        return noon + (beforeNoon ? -h : h);
    }

    static double AsrTime(double jd, double factor, double t)
    {
        var (decl, _) = Sun(jd + t);
        double angle = -Acot(factor + Tan(Math.Abs(Lat - decl)));
        return SunAngleTime(jd, angle, t, false);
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
