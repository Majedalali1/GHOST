using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameHUD;

/// <summary>
/// Finds the city that prayer times are for: by name, by coordinates, or where the PC is. Asked only when the user presses the button,
/// and then kept in the settings: the times themselves need no internet. Names come from GeoNames through open-meteo.com.
/// </summary>
public static class Places
{
    static readonly HttpClient Http = NewClient();
    static HttpClient NewClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Vitrio");
        return http;
    }

    static string Tongue => Rtl ? "ar" : "en";
    static string Num(double x) => x.ToString("0.#####", CultureInfo.InvariantCulture);
    static string Str(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? Clean(v.GetString()!) : "";
    static double Dbl(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
    // Some names carry marks for the direction of writing.
    static string Clean(string s) => Regex.Replace(s, @"\p{Cf}", "").Trim();

    // ---------- by name ----------

    /// <summary>Cities of that name, the likeliest first. Throws when there's no connection.</summary>
    public static async Task<List<PrayerCity>> Search(string text, CancellationToken ct = default)
    {
        text = text.Trim();
        if (Point(text) is var (lat, lng)) return new() { await At(lat, lng, ct) };

        var found = await Named(text, ct);
        // "Bosra of Syria": the list may have only the first word.
        if (found.Count == 0 && text.IndexOf(' ') is > 0 and var i && Regex.IsMatch(text, @"\p{IsArabic}")) found = await Named(text[..i], ct);
        return found;
    }

    static async Task<List<PrayerCity>> Named(string text, CancellationToken ct)
    {
        var lists = await Task.WhenAll(Tongues(text).SelectMany(l => Spellings(text).Select(s => Ask(s, l, ct))));
        string want = Lang.Plain(text);
        // A big city first, unless a smaller one has exactly that name.
        return lists.SelectMany(l => l).DistinctBy(c => (Math.Round(c.City.Lat, 2), Math.Round(c.City.Lng, 2)))
            .OrderByDescending(c => Math.Log10(c.People + 1) + (Lang.Plain(c.City.Name) == want ? 1.5 : 0)).Select(c => c.City)
            .DistinctBy(c => c.Full).Take(6).ToList();
    }

    /// <summary>A name is only found in the language it's asked in: the program's, Windows', and those written in its letters.</summary>
    static IEnumerable<string> Tongues(string text)
    {
        var all = new List<string> { Tongue };
        if (Regex.IsMatch(text, @"\p{IsArabic}")) all.AddRange(new[] { "ar", "fa", "ur" });
        else if (Regex.IsMatch(text, @"\p{IsCyrillic}")) all.AddRange(new[] { "ru", "uk" });
        else if (Regex.IsMatch(text, @"\p{IsGreek}")) all.Add("el");
        else if (Regex.IsMatch(text, @"\p{IsHebrew}")) all.Add("he");
        else if (Regex.IsMatch(text, @"\p{IsDevanagari}")) all.Add("hi");
        else if (Regex.IsMatch(text, @"\p{IsHangulSyllables}")) all.Add("ko");
        else if (Regex.IsMatch(text, @"[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}]")) all.AddRange(new[] { "zh", "ja" });
        else all.AddRange(new[] { CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "en", "de", "fr", "es", "tr" }); // Wien, Lisbonne, İzmir…
        return all.Distinct();
    }

    static async Task<List<(PrayerCity City, double People)>> Ask(string name, string tongue, CancellationToken ct)
    {
        using var doc = await Http.GetFromJsonAsync<JsonDocument>($"https://geocoding-api.open-meteo.com/v1/search?count=10&language={tongue}&name={Uri.EscapeDataString(name)}", ct);
        var found = new List<(PrayerCity, double)>();
        if (doc == null || !doc.RootElement.TryGetProperty("results", out var all)) return found;
        foreach (var r in all.EnumerateArray())
        {
            if (!Str(r, "feature_code").StartsWith("PPL")) continue; // towns, not airports or islands
            string code = Str(r, "country_code"), town = Str(r, "name"), region = Str(r, "admin1");
            found.Add((new PrayerCity { Name = town, Region = Where(town, region, Str(r, "country"), code), Country = code, Lat = Dbl(r, "latitude"), Lng = Dbl(r, "longitude"), Height = Dbl(r, "elevation"), Zone = Str(r, "timezone") }, Dbl(r, "population")));
        }
        return found;
    }

    /// <summary>The region and the country. In Jerusalem and around it the region says enough.</summary>
    static string Where(string town, string region, string country, string code) =>
        PrayerCity.Join(region == town ? "" : region, code is "IL" or "PS" ? "" : country);

    /// <summary>The name as it was typed and as the list may have it: the same Arabic name is written in more than one way.</summary>
    static IEnumerable<string> Spellings(string text)
    {
        string bare = Regex.Replace(text, "[أإآ]", "ا"), t = Regex.Replace(bare, @"ه\b", "ة"), h = Regex.Replace(bare, @"ة\b", "ه"), y = Regex.Replace(bare, @"ى\b", "ي");
        var all = new List<string> { text, bare, t, h, y };
        if (bare is "عمان") all.Add("عمّان"); // Jordan's capital is only listed with its shadda
        return all.Distinct();
    }

    // ---------- by coordinates ----------

    /// <summary>"32.61, 36.10", as maps give it.</summary>
    public static (double Lat, double Lng)? Point(string text)
    {
        var m = Regex.Match(text, @"^\(?\s*([+-]?\d{1,2}(?:\.\d+)?)°?\s*[,،;\s]\s*([+-]?\d{1,3}(?:\.\d+)?)°?\s*\)?$", RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        double lat = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), lng = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return Math.Abs(lat) <= 90 && Math.Abs(lng) <= 180 ? (lat, lng) : null;
    }

    /// <summary>The place at a point, with its name, country and time zone.</summary>
    static async Task<PrayerCity> At(double lat, double lng, CancellationToken ct)
    {
        string at = $"latitude={Num(lat)}&longitude={Num(lng)}";
        var name = Http.GetFromJsonAsync<JsonDocument>($"https://api.bigdatacloud.net/data/reverse-geocode-client?{at}&localityLanguage={Tongue}", ct);
        var sky = Http.GetFromJsonAsync<JsonDocument>($"https://api.open-meteo.com/v1/forecast?{at}&timezone=auto", ct);
        await Task.WhenAll(name, sky);
        using var n = name.Result!; using var s = sky.Result!;
        string code = Str(n.RootElement, "countryCode"), town = Str(n.RootElement, "city"), region = Str(n.RootElement, "principalSubdivision");
        if (town == "") town = Str(n.RootElement, "locality");
        if (town == "") town = region != "" ? region : $"{Num(Math.Round(lat, 2))}, {Num(Math.Round(lng, 2))}";
        return new PrayerCity { Name = town, Region = Where(town, region, Str(n.RootElement, "countryName"), code), Country = code, Lat = lat, Lng = lng, Height = Dbl(s.RootElement, "elevation"), Zone = Str(s.RootElement, "timezone") };
    }

    // ---------- where the PC is ----------

    /// <summary>Sure: Windows itself said so. Elsewhere: the connection comes out in another time zone than the PC's (a VPN), so City is only what it looks like.</summary>
    public sealed record Found(PrayerCity? City, bool Sure, bool Elsewhere);

    public static async Task<Found> Here(CancellationToken ct = default)
    {
        if (await Task.Run(() => PcLocation.Read(ct), ct) is var (lat, lng)) return new(await At(lat, lng, ct), true, false);
        using var doc = await Http.GetFromJsonAsync<JsonDocument>("https://get.geojs.io/v1/ip/geo.json", ct);
        var r = doc!.RootElement;
        if (!double.TryParse(Str(r, "latitude"), NumberStyles.Float, CultureInfo.InvariantCulture, out double la) || !double.TryParse(Str(r, "longitude"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lo)) return new(null, false, false);
        var city = await At(la, lo, ct);
        return new(city, false, !SameClock(city.Zone));
    }

    /// <summary>Is that the time zone Windows is set to?</summary>
    static bool SameClock(string zone) => !TimeZoneInfo.TryConvertIanaIdToWindowsId(zone, out var id) || id == TimeZoneInfo.Local.Id
        || TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var mine) && mine == zone;
}
