using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;

namespace GameHUD;

/// <summary>One line of the chat with the game assistant.</summary>
public sealed class AiTurn
{
    public bool User;
    public string Text = "";
    public byte[]? Image;
}

/// <summary>
/// The in-game assistant: a screenshot of the game plus a question, sent to Google's Gemini (free tier), with
/// the game's Fandom wiki looked up when the model asks for it. Nothing here runs until the hotkey is pressed:
/// no timers, no background work, nothing loaded at start.
/// </summary>
public static class GameAssistant
{
    public const string DefaultModel = "gemini-3.8-flash";
    static readonly string[] FallbackModels = { "gemini-3.8-flash", "gemini-3.6-flash", "gemini-3-flash-preview", "gemini-2.5-flash" };
    const string Api = "https://generativelanguage.googleapis.com/v1beta";

    static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(90) };
    static readonly HttpClient Wiki = new(new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(10) };

    static GameAssistant()
    {
        Wiki.DefaultRequestHeaders.UserAgent.ParseAdd("GameHUD/2.1 (game helper)");
    }

    // ---------- the key, kept encrypted for this Windows user ----------

    public static bool HasKey(Settings s) => !string.IsNullOrEmpty(s.AiKey);

    public static string? Key(Settings s)
    {
        if (string.IsNullOrEmpty(s.AiKey)) return null;
        try { return Encoding.UTF8.GetString(Dpapi(Convert.FromBase64String(s.AiKey), false)); }
        catch { return null; }
    }

    public static void SetKey(Settings s, string key)
    {
        key = key.Trim();
        s.AiKey = key == "" ? "" : Convert.ToBase64String(Dpapi(Encoding.UTF8.GetBytes(key), true));
        s.Save();
    }

    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true)] static extern bool CryptProtectData(ref Blob input, string? desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);
    [DllImport("crypt32.dll", SetLastError = true)] static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

    static byte[] Dpapi(byte[] data, bool protect)
    {
        var h = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var input = new Blob { Size = data.Length, Data = h.AddrOfPinnedObject() };
            var output = new Blob();
            bool ok = protect ? CryptProtectData(ref input, "GameHUD", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref output)
                              : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref output);
            if (!ok) throw new InvalidOperationException("DPAPI " + Marshal.GetLastWin32Error());
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            LocalFree(output.Data);
            return result;
        }
        finally { h.Free(); }
    }

    // ---------- the screenshot ----------

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT rect, int size);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    /// <summary>
    /// The game's window as a JPEG (longest side ≤ 1536 px, ~150–300 KB). Only that window, not the whole screen,
    /// so notifications or other windows don't go along. <paramref name="black"/> is set when the game draws in a
    /// way the screen copy can't see (exclusive full screen).
    /// </summary>
    public static byte[]? Capture(IntPtr hwnd, out bool black)
    {
        black = false;
        RECT r;
        if (hwnd == IntPtr.Zero || DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out r, Marshal.SizeOf<RECT>()) != 0)
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out r)) r = Screen();
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        if (w < 200 || h < 150) { r = Screen(); w = r.Right - r.Left; h = r.Bottom - r.Top; }
        try
        {
            using var shot = new Drawing.Bitmap(w, h, DrawingImaging.PixelFormat.Format32bppRgb);
            using (var g = Drawing.Graphics.FromImage(shot))
                g.CopyFromScreen(r.Left, r.Top, 0, 0, new Drawing.Size(w, h), Drawing.CopyPixelOperation.SourceCopy);
            black = IsBlack(shot);

            double scale = Math.Min(1.0, 1536.0 / Math.Max(w, h));
            int sw = Math.Max(1, (int)(w * scale)), sh = Math.Max(1, (int)(h * scale));
            using var small = new Drawing.Bitmap(sw, sh, DrawingImaging.PixelFormat.Format24bppRgb);
            using (var g = Drawing.Graphics.FromImage(small))
            {
                g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                g.DrawImage(shot, 0, 0, sw, sh);
            }
            var jpeg = DrawingImaging.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == DrawingImaging.ImageFormat.Jpeg.Guid);
            using var ps = new DrawingImaging.EncoderParameters(1);
            ps.Param[0] = new DrawingImaging.EncoderParameter(DrawingImaging.Encoder.Quality, 82L);
            using var ms = new MemoryStream();
            small.Save(ms, jpeg, ps);
            return ms.ToArray();
        }
        catch { return null; }
    }

    static RECT Screen()
    {
        var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        return new RECT { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom };
    }

    static bool IsBlack(Drawing.Bitmap b)
    {
        int dark = 0, n = 0;
        for (int y = 1; y < 12; y++)
            for (int x = 1; x < 20; x++)
            {
                var c = b.GetPixel(b.Width * x / 20, b.Height * y / 12);
                n++;
                if (c.R + c.G + c.B < 12) dark++;
            }
        return dark > n * 0.97;
    }

    // ---------- asking Gemini ----------

    static string SpoilerRule(string level) => level switch
    {
        "hint" => "أعطِ تلميحاً صغيراً فقط بجملة أو جملتين، بدون أن تحرق الحل أو تذكر الخطوات كلها.",
        "full" => "أعطِ الحل الكامل خطوة بخطوة بوضوح.",
        _ => "اشرح باختصار ووضوح ما الذي يجب فعله، بخطوات قليلة.",
    };

    static string SystemPrompt(string game, string spoiler, bool searched) =>
        $"""
        أنت مساعد ألعاب فيديو داخل برنامج GameHUD. اللاعب يلعب الآن: «{game}».
        معك لقطة شاشة من اللعبة وسؤال اللاعب. اعتمد على ما تراه في الصورة وعلى معرفتك باللعبة.
        جاوب بالعربي البسيط (لهجة شامية خفيفة مقبولة)، وأسماء الأشياء داخل اللعبة اكتبها كما هي بالإنجليزي.
        {SpoilerRule(spoiler)}
        خلي الجواب قصير ويناسب شخص بنص اللعب: أسطر قصيرة، ونقاط إذا لزم. لا تكتب مقدمات ولا خاتمة.
        إذا ما كنت متأكد لا تخترع؛ قل إنك مو متأكد.
        """ + (searched ? "" : """

        إذا كنت تحتاج معلومات عن هذه اللعبة بالتحديد (بوس، لغز، مكان، غرض) ولست متأكداً منها، فلا تجب الآن،
        بل اكتب سطراً واحداً فقط بهذا الشكل بالضبط ولا شيء غيره:
        SEARCH: <عبارة بحث قصيرة بالإنجليزية لويكي اللعبة>
        """);

    /// <summary>
    /// Answers the last user turn. Streams the text through <paramref name="onText"/>; <paramref name="onStatus"/>
    /// gets short progress lines ("looking in the wiki…"). Returns the full answer, or throws with a readable message.
    /// </summary>
    public static async Task<string> Ask(Settings s, string game, string exeName, List<AiTurn> chat, string spoiler,
        Action<string> onText, Action<string> onStatus, CancellationToken ct)
    {
        string key = Key(s) ?? throw new InvalidOperationException("ما في مفتاح جيميناي. حطه من الإعدادات ← المساعد.");

        // First pass: the model may ask for the wiki instead of answering.
        var buffer = new StringBuilder();
        bool decided = false, search = false;
        void First(string t)
        {
            buffer.Append(t);
            if (decided) { if (!search) onText(t); return; }
            string head = buffer.ToString().TrimStart();
            if (head.Length < 7 && "SEARCH:".StartsWith(head, StringComparison.OrdinalIgnoreCase)) return;
            decided = true;
            search = head.StartsWith("SEARCH:", StringComparison.OrdinalIgnoreCase);
            if (!search) onText(buffer.ToString());
        }
        string answer = await Generate(s, key, SystemPrompt(game, spoiler, false), chat, First, ct);
        if (!answer.TrimStart().StartsWith("SEARCH:", StringComparison.OrdinalIgnoreCase))
        {
            if (!decided) onText(answer); // a very short answer that was still being held back
            return answer;
        }

        string query = answer.Trim().Split('\n')[0]["SEARCH:".Length..].Trim();
        onStatus($"🔎 عم دوّر بويكي اللعبة: {query}");
        string? wiki = null;
        try { wiki = await LookUp(s, game, exeName, query, ct); } catch (OperationCanceledException) { throw; } catch { }
        onStatus(wiki != null ? "📖 لقيت بالويكي، عم يكتب الجواب…" : "ما لقيت شي بالويكي، رح يجاوب من معرفته…");

        var withWiki = new List<AiTurn>(chat)
        {
            new() { User = false, Text = "SEARCH: " + query },
            new() { User = true, Text = wiki != null
                ? $"هذا ما وجدته في ويكي اللعبة عن «{query}»:\n\n{wiki}\n\nالآن جاوب على سؤالي الأصلي اعتماداً على الصورة وعلى هذه المعلومات."
                : "لم أجد شيئاً في الويكي. جاوب على سؤالي الأصلي بأفضل ما تعرف، وقل إذا لم تكن متأكداً." },
        };
        return await Generate(s, key, SystemPrompt(game, spoiler, true), withWiki, onText, ct);
    }

    /// <summary>Just checks the key and the model with a tiny text request.</summary>
    public static async Task<string> Test(Settings s, CancellationToken ct)
    {
        string key = Key(s) ?? throw new InvalidOperationException("ما في مفتاح.");
        var chat = new List<AiTurn> { new() { User = true, Text = "قل «تمام» فقط." } };
        string a = await Generate(s, key, "جاوب بكلمة واحدة.", chat, _ => { }, ct);
        return $"✓ شغّال ({ModelInUse ?? s.AiModel}): {a.Trim()}";
    }

    /// <summary>The model that answered last (after any fallback).</summary>
    public static string? ModelInUse { get; private set; }

    static async Task<string> Generate(Settings s, string key, string system, List<AiTurn> chat, Action<string> onText, CancellationToken ct)
    {
        string first = string.IsNullOrWhiteSpace(s.AiModel) ? DefaultModel : s.AiModel.Trim();
        var models = new[] { ModelInUse ?? first, first }.Concat(FallbackModels).Distinct().ToList();
        Exception? last = null;
        foreach (var model in models)
        {
            foreach (bool thinking in new[] { true, false })
            {
                try
                {
                    string r = await Stream(key, model, system, chat, thinking, onText, ct);
                    ModelInUse = model;
                    return r;
                }
                catch (GeminiError e) when (e.Status == 400 && thinking && e.Message.Contains("think", StringComparison.OrdinalIgnoreCase)) { last = e; continue; }
                catch (GeminiError e) when (e.Status == 404) { last = e; break; } // model gone: next one
                catch (GeminiError e) { throw new InvalidOperationException(Friendly(e)); }
            }
        }
        // generateContent didn't know any model: try the newer Interactions endpoint once.
        try { string r = await Interactions(key, first, system, chat, ct); onText(r); ModelInUse = first; return r; }
        catch (GeminiError e) { throw new InvalidOperationException(Friendly(e)); }
        catch (Exception) when (last is GeminiError ge) { throw new InvalidOperationException(Friendly(ge)); }
    }

    sealed class GeminiError : Exception
    {
        public int Status;
        public GeminiError(int status, string msg) : base(msg) { Status = status; }
    }

    static string Friendly(GeminiError e) => e.Status switch
    {
        400 when e.Message.Contains("API_KEY", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("API key", StringComparison.OrdinalIgnoreCase)
            => "المفتاح غلط أو انمسح. اعمل واحد جديد من aistudio.google.com وحطه بالإعدادات.",
        401 or 403 => "جيميناي رفض المفتاح (ما إله صلاحية أو المنطقة مو مدعومة): " + Short(e.Message),
        429 => "خلص الحد المجاني لهلق. استنى شوي (أو لبكرا) وجرّب، أو اختار موديل تاني بالإعدادات.",
        404 => "الموديل مو موجود: " + Short(e.Message),
        >= 500 => "سيرفرات جيميناي معلّقة هلق، جرّب كمان شوي.",
        _ => $"جيميناي رجّع خطأ {e.Status}: " + Short(e.Message),
    };

    static string Short(string m) => m.Length > 200 ? m[..200] + "…" : m;

    static JsonObject Body(string system, List<AiTurn> chat, bool thinking)
    {
        int lastImage = chat.FindLastIndex(t => t.Image != null);
        var contents = new JsonArray();
        for (int i = 0; i < chat.Count; i++)
        {
            var t = chat[i];
            var parts = new JsonArray();
            if (t.Text != "") parts.Add(new JsonObject { ["text"] = t.Text });
            // Only the newest picture goes along: older ones would just make every request bigger and slower.
            if (i == lastImage) parts.Add(new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = "image/jpeg", ["data"] = Convert.ToBase64String(t.Image!) } });
            if (parts.Count == 0) continue;
            contents.Add(new JsonObject { ["role"] = t.User ? "user" : "model", ["parts"] = parts });
        }
        var gen = new JsonObject { ["maxOutputTokens"] = 2048 };
        if (thinking) gen["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" }; // quick answers matter more than deep thought here
        return new JsonObject
        {
            ["system_instruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) },
            ["contents"] = contents,
            ["generationConfig"] = gen,
        };
    }

    static async Task<string> Stream(string key, string model, string system, List<AiTurn> chat, bool thinking, Action<string> onText, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Api}/models/{model}:streamGenerateContent?alt=sse")
        {
            Content = new StringContent(Body(system, chat, thinking).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-goog-api-key", key);
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode) throw new GeminiError((int)res.StatusCode, ErrorText(await res.Content.ReadAsStringAsync(ct)));

        var all = new StringBuilder();
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct), Encoding.UTF8);
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) != null)
        {
            if (!line.StartsWith("data:")) continue;
            JsonNode? node;
            try { node = JsonNode.Parse(line[5..].Trim()); } catch { continue; }
            if (node?["error"] is JsonNode err) throw new GeminiError(err["code"]?.GetValue<int>() ?? 500, err["message"]?.GetValue<string>() ?? "");
            if (node?["promptFeedback"]?["blockReason"] is JsonNode block && all.Length == 0)
                throw new GeminiError(400, "جيميناي رفض يجاوب على هالسؤال (" + block + ")");
            var parts = node?["candidates"]?[0]?["content"]?["parts"] as JsonArray;
            if (parts == null) continue;
            foreach (var p in parts)
            {
                if (p?["thought"]?.GetValueKind() == JsonValueKind.True) continue;
                if (p?["text"]?.GetValue<string>() is { Length: > 0 } t) { all.Append(t); onText(t); }
            }
        }
        return all.ToString();
    }

    /// <summary>Google's newer endpoint, as a fallback; not streamed. The whole chat goes as one transcript.</summary>
    static async Task<string> Interactions(string key, string model, string system, List<AiTurn> chat, CancellationToken ct)
    {
        var transcript = new StringBuilder();
        foreach (var t in chat) transcript.Append(t.User ? "اللاعب: " : "أنت: ").AppendLine(t.Text);
        var input = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = transcript.ToString() });
        if (chat.LastOrDefault(t => t.Image != null)?.Image is { } img)
            input.Add(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(img), ["mime_type"] = "image/jpeg" });
        var body = new JsonObject { ["model"] = model, ["input"] = input, ["system_instruction"] = system };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Api}/interactions")
        { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Add("x-goog-api-key", key);
        req.Headers.Add("Api-Revision", "2026-05-20");
        using var res = await Http.SendAsync(req, ct);
        string json = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new GeminiError((int)res.StatusCode, ErrorText(json));
        var root = JsonNode.Parse(json);
        if (root?["output_text"]?.GetValue<string>() is { Length: > 0 } direct) return direct;
        var sb = new StringBuilder();
        foreach (var arr in new[] { root?["outputs"], root?["steps"], root?["output"] })
            if (arr is JsonArray a) CollectText(a, sb);
        return sb.Length > 0 ? sb.ToString() : throw new GeminiError(500, "جواب فاضي");
    }

    static void CollectText(JsonNode? n, StringBuilder sb)
    {
        switch (n)
        {
            case JsonArray a: foreach (var x in a) CollectText(x, sb); break;
            case JsonObject o:
                string type = o["type"]?.GetValueKind() == JsonValueKind.String ? o["type"]!.GetValue<string>() : "";
                if (type.Contains("thought") || type.Contains("user") || type.Contains("input")) return;
                if (type == "text" && o["text"]?.GetValueKind() == JsonValueKind.String) { sb.Append(o["text"]!.GetValue<string>()); return; }
                foreach (var kv in o) CollectText(kv.Value, sb);
                break;
        }
    }

    static string ErrorText(string json)
    {
        try { return JsonNode.Parse(json)?["error"]?["message"]?.GetValue<string>() ?? json; }
        catch { return json; }
    }

    // ---------- the game's wiki (Fandom, free and open) ----------

    /// <summary>Finds the game's Fandom wiki, searches it, and returns the best pages as plain text (≤ ~8000 chars).</summary>
    public static async Task<string?> LookUp(Settings s, string game, string exeName, string query, CancellationToken ct)
    {
        string? host = await FindWiki(s, game, exeName, ct);
        if (host == null) return null;
        var found = await GetJson($"https://{host}/api.php?action=query&list=search&srlimit=8&srprop=size&format=json&srsearch={Uri.EscapeDataString(query)}", ct);
        // Skip stubs and empty pages (small wikis have many).
        var titles = (found?["query"]?["search"] as JsonArray)?
            .Where(x => (x?["size"]?.GetValue<int>() ?? 1000) >= 400)
            .Select(x => x?["title"]?.GetValue<string>()).Where(t => t != null).Take(2).ToList();
        if (titles == null || titles.Count == 0) return null;
        var sb = new StringBuilder();
        foreach (var title in titles)
        {
            var page = await GetJson($"https://{host}/api.php?action=parse&prop=wikitext&format=json&formatversion=2&redirects=1&page={Uri.EscapeDataString(title!)}", ct);
            string? text = page?["parse"]?["wikitext"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(text)) continue;
            string plain = Plain(text);
            if (plain.Length > 4200) plain = plain[..4200] + " …";
            sb.Append("### ").AppendLine(title).AppendLine(plain).AppendLine();
        }
        return sb.Length > 0 ? sb.ToString() : null;
    }

    static readonly Dictionary<string, string?> _wikiCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Fandom host for a game: from settings, from the cache, or by trying likely names.</summary>
    public static async Task<string?> FindWiki(Settings s, string game, string exeName, CancellationToken ct)
    {
        string id = Norm(game) != "" ? Norm(game) : Norm(exeName);
        if (s.AiWikis.TryGetValue(id, out var saved) && saved != "") return saved;
        if (_wikiCache.TryGetValue(id, out var cached)) return cached;
        foreach (var slug in Slugs(game, exeName))
        {
            string host = slug + ".fandom.com";
            try
            {
                var res = await Wiki.GetAsync($"https://{host}/api.php?action=query&meta=siteinfo&format=json", ct);
                // A wiki that moved points to its new name (phantomblade → phantom-blade); an unknown one points to
                // Fandom's "not a valid community" page, which isn't a wiki's api.php.
                if ((int)res.StatusCode is 301 or 302 or 308 && res.Headers.Location is { } to
                    && to.IsAbsoluteUri && to.Host.EndsWith(".fandom.com") && !to.Host.StartsWith("community.") && to.AbsolutePath == "/api.php")
                {
                    res.Dispose();
                    host = to.Host;
                    res = await Wiki.GetAsync($"https://{host}/api.php?action=query&meta=siteinfo&format=json", ct);
                }
                using var _ = res;
                if (res.StatusCode != HttpStatusCode.OK) continue;
                if (!(await res.Content.ReadAsStringAsync(ct)).Contains("\"sitename\"")) continue;
                _wikiCache[id] = host;
                s.AiWikis[id] = host;
                s.Save();
                return host;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }
        _wikiCache[id] = null;
        return null;
    }

    static string Norm(string x) => Regex.Replace(x.ToLowerInvariant(), "[^a-z0-9]", "");

    static IEnumerable<string> Slugs(string game, string exe)
    {
        var seen = new HashSet<string>();
        IEnumerable<string> From(string name)
        {
            name = Regex.Replace(name, @"[™®©]", "");
            string main = Regex.Split(name, @"\s[:\-–—]\s|:\s")[0];
            var words = Regex.Split(main.ToLowerInvariant(), @"[^a-z0-9]+").Where(w => w != "" && w != "the").ToList();
            if (words.Count == 0) yield break;
            yield return Norm(name);
            yield return string.Concat(words);
            if (words.Count > 1) yield return string.Join("-", words);
            if (words.Count > 2) { yield return string.Concat(words.Take(2)); yield return string.Join("-", words.Take(2)); }
            yield return words[0];
            if (words.Count > 1 && words[^1].Length >= 5) yield return words[^1];
        }
        foreach (var src in new[] { game, exe })
            foreach (var slug in From(src ?? ""))
                if (slug.Length >= 3 && slug.Length <= 40 && seen.Add(slug)) yield return slug;
    }

    static async Task<JsonNode?> GetJson(string url, CancellationToken ct)
    {
        using var res = await Wiki.GetAsync(url, ct);
        if (!res.IsSuccessStatusCode) return null;
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Rough wikitext → readable text: templates, tables, refs and markup out; links keep their words.</summary>
    static string Plain(string w)
    {
        w = Regex.Replace(w, @"<!--.*?-->", "", RegexOptions.Singleline);
        w = Regex.Replace(w, @"<ref[^>]*/>|<ref[^>]*>.*?</ref>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        for (int i = 0; i < 8; i++)
        {
            string before = w;
            w = Regex.Replace(w, @"\{\{[^{}]*\}\}", "");
            if (w == before) break;
        }
        w = Regex.Replace(w, @"\{\|.*?\|\}", "", RegexOptions.Singleline);
        w = Regex.Replace(w, @"\[\[(?:File|Image|Category|Datei|Fichier):[^\]]*\]\]", "", RegexOptions.IgnoreCase);
        w = Regex.Replace(w, @"\[\[[^\]|]*\|([^\]]*)\]\]", "$1");
        w = Regex.Replace(w, @"\[\[([^\]]*)\]\]", "$1");
        w = Regex.Replace(w, @"\[https?://\S+\s([^\]]*)\]", "$1");
        w = Regex.Replace(w, @"'{2,}", "");
        w = Regex.Replace(w, @"<[^>]+>", "");
        w = Regex.Replace(w, @"^\s*__\w+__\s*$", "", RegexOptions.Multiline);
        w = Regex.Replace(w, @"\n{3,}", "\n\n");
        return w.Trim();
    }
}
