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

/// <summary>
/// The in-game assistant: a screenshot of the game plus a question, sent to Google's Gemini (free tier), with
/// the game's Fandom wiki looked up when the model asks for it. Nothing here runs until the hotkey is pressed:
/// no timers, no background work, nothing loaded at start.
/// </summary>
public static class GameAssistant
{
    public const string DefaultModel = "gemini-3.8-flash";
    static readonly string[] FallbackModels = { "gemini-3.8-flash", "gemini-3.6-flash", "gemini-3.5-flash-lite", "gemini-3.1-flash-lite" };
    /// <summary>Test runs only: a stand-in server on this PC. The real key is never sent to it.</summary>
    static readonly string? TestApi = Environment.GetEnvironmentVariable("GAMEHUD_AIAPI") is { } t && t.StartsWith("http://127.0.0.1:") ? t : null;
    static readonly string Api = TestApi ?? "https://generativelanguage.googleapis.com/v1beta";

    /// <summary>Sent through onText when an answer broke off and starts over: forget what was written so far.</summary>
    public const string StartOver = "\0";

    static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = DecompressionMethods.All })
    { Timeout = Timeout.InfiniteTimeSpan }; // Stream and Interactions have their own, shorter limits
    static readonly HttpClient Wiki = new(new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(10) };

    static GameAssistant()
    {
        Wiki.DefaultRequestHeaders.UserAgent.ParseAdd("GameHUD/2.3 (game helper)");
    }

    // ---------- the key, kept encrypted for this Windows user ----------

    public static bool HasKey(Settings s) => !string.IsNullOrEmpty(s.AiKey);

    public static string? Key(Settings s)
    {
        if (TestApi != null) return "test";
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

    /// <summary>Where the game's window is, in screen pixels (the whole main screen when there's no usable window).</summary>
    public static Drawing.Rectangle Area(IntPtr hwnd)
    {
        RECT r;
        if (hwnd == IntPtr.Zero || DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out r, Marshal.SizeOf<RECT>()) != 0)
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out r)) r = Screen();
        if (r.Right - r.Left < 200 || r.Bottom - r.Top < 150) r = Screen();
        return Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>
    /// The game's window as a JPEG (longest side ≤ 1536 px, ~150–300 KB). Only that window, not the whole screen,
    /// so notifications or other windows don't go along. <paramref name="black"/> is set when the game draws in a
    /// way the screen copy can't see (exclusive full screen).
    /// </summary>
    public static byte[]? Capture(IntPtr hwnd, out bool black)
    {
        black = false;
        var r = Area(hwnd);
        int w = r.Width, h = r.Height;
        try
        {
            using var shot = new Drawing.Bitmap(w, h, DrawingImaging.PixelFormat.Format32bppRgb);
            using (var g = Drawing.Graphics.FromImage(shot))
                g.CopyFromScreen(r.Left, r.Top, 0, 0, new Drawing.Size(w, h), Drawing.CopyPixelOperation.SourceCopy);
            black = IsBlack(shot);

            return Jpeg(shot, 1536, 82);
        }
        catch { return null; }
    }

    static byte[] Jpeg(Drawing.Image from, int longest, long quality)
    {
        double scale = Math.Min(1.0, (double)longest / Math.Max(from.Width, from.Height));
        int sw = Math.Max(1, (int)(from.Width * scale)), sh = Math.Max(1, (int)(from.Height * scale));
        using var small = new Drawing.Bitmap(sw, sh, DrawingImaging.PixelFormat.Format24bppRgb);
        using (var g = Drawing.Graphics.FromImage(small))
        {
            g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(from, 0, 0, sw, sh);
        }
        var jpeg = DrawingImaging.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == DrawingImaging.ImageFormat.Jpeg.Guid);
        using var ps = new DrawingImaging.EncoderParameters(1);
        ps.Param[0] = new DrawingImaging.EncoderParameter(DrawingImaging.Encoder.Quality, quality);
        using var ms = new MemoryStream();
        small.Save(ms, jpeg, ps);
        return ms.ToArray();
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

    static string Speak => Code switch
    {
        English => "Answer in plain English only, including the short names after MARK, whatever language these instructions are in.",
        Formal => "جاوب بالعربية الفصحى البسيطة، بلا أي لهجة، وأسماء الأشياء داخل اللعبة اكتبها كما هي بالإنجليزي.",
        _ => "جاوب بالعربي البسيط (لهجة شامية خفيفة مقبولة)، وأسماء الأشياء داخل اللعبة اكتبها كما هي بالإنجليزي.",
    };

    static string SystemPrompt(string game, string spoiler, bool searched, bool image, bool history) =>
        $"""
        أنت مساعد ألعاب فيديو داخل برنامج GameHUD. اللاعب يلعب الآن: «{game}».
        معك لقطة شاشة من اللعبة وسؤال اللاعب. اعتمد على ما تراه في الصورة وعلى معرفتك باللعبة.
        {Speak}
        {SpoilerRule(spoiler)}
        خلي الجواب قصير ويناسب شخص بنص اللعب: أسطر قصيرة، ونقاط إذا لزم. لا تكتب مقدمات ولا خاتمة.
        إذا ما كنت متأكد لا تخترع؛ قل إنك مو متأكد.
        اللعبة ممكن تكون أحدث من معلوماتك: اعتبرها النسخة الكاملة الصادرة، ولا تقل إنها ديمو أو لم تصدر بعد إلا إذا كان هذا مكتوباً في الصورة.
        """ + (!history ? "" : """

        هذه محادثة مستمرة مع نفس اللاعب عن نفس اللعبة، وقد تمتد لأيام. تذكّر ما قيل فيها وابنِ عليه مثل أي محادثة عادية.
        قد ترى صوراً قديمة قبل الصورة الأخيرة. الوضع الحالي هو الصورة الأخيرة دائماً؛ والقديمة للمقارنة فقط:
        إذا سأل اللاعب عن فرق أو عن شيء اختفى، قارن بين الصور فعلاً وقل ما تغيّر ولماذا على الأغلب.
        ما بين قوسين [ ] عن الصور هو ملاحظات من البرنامج، لا تكررها في جوابك.
        """) + (!image ? "" : """

        إذا كان جوابك يشير إلى مكان أو شيء ظاهر فعلاً في الصورة الأخيرة (علامة على الخريطة، باب، غرض، جزء من البوس)،
        فأضف في آخر الجواب سطراً لكل مكان، ثلاثة كحد أقصى، بهذا الشكل بالضبط:
        MARK: [ymin, xmin, ymax, xmax] اسم قصير
        الأرقام هي المستطيل الضيق حول الشيء نفسه، من 0 إلى 1000 بالنسبة لأبعاد الصورة.
        إذا كان الشيء ظاهراً لكنك تخمّن ما هو أو ماذا يعني (مثلاً علامة على الخريطة لا تعرف أكيد أنها مكان البوس)، فاكتب MARK? بدل MARK:
        MARK?: [ymin, xmin, ymax, xmax] اسم قصير
        لا تكتب MARK أبداً لشيء غير ظاهر في الصورة، ولا تذكر الأرقام داخل الجواب.
        """) + (searched ? "" : """

        إذا كنت تحتاج معلومات عن هذه اللعبة بالتحديد (بوس، لغز، مكان، غرض) ولست متأكداً منها، أو طلب اللاعب البحث في الويكي، فلا تجب الآن،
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
        string key = Key(s) ?? throw new InvalidOperationException(Tr("ما في مفتاح جيميناي. حطه من الإعدادات ← المساعد."));

        string question = chat.LastOrDefault(t => t.User)?.Text ?? "";
        chat = Prepare(chat);
        bool image = chat.Any(t => t.Image != null), history = chat.Count > 1;
        // Asking first whether the wiki is needed doubles the wait, so only where it's likely to help.
        bool direct = !WikiWords.IsMatch(question);

        // First pass: the model may ask for the wiki instead of answering.
        var buffer = new StringBuilder();
        bool decided = false, search = false;
        void First(string t)
        {
            if (t == StartOver) { buffer.Clear(); decided = search = false; onText(t); return; }
            buffer.Append(t);
            if (decided) { if (!search) onText(t); return; }
            string head = buffer.ToString().TrimStart();
            if (head.Length < 7 && "SEARCH:".StartsWith(head, StringComparison.OrdinalIgnoreCase)) return;
            decided = true;
            search = head.StartsWith("SEARCH:", StringComparison.OrdinalIgnoreCase);
            if (!search) onText(buffer.ToString());
        }
        string answer = await Generate(s, key, SystemPrompt(game, spoiler, direct, image, history), chat, First, onStatus, ct);
        if (!answer.TrimStart().StartsWith("SEARCH:", StringComparison.OrdinalIgnoreCase))
        {
            if (!decided) onText(answer); // a very short answer that was still being held back
            return answer;
        }

        string query = answer.Trim().Split('\n')[0]["SEARCH:".Length..].Trim();
        onStatus(Tf($"🔎 عم دوّر بويكي اللعبة: {query}"));
        string? wiki = null;
        try { wiki = await LookUp(s, game, exeName, query, ct); } catch (OperationCanceledException) { throw; } catch { }
        onStatus(wiki != null ? Tr("📖 لقيت بالويكي، عم يكتب الجواب…") : Tr("ما لقيت شي بالويكي، رح يجاوب من معرفته…"));

        var withWiki = new List<AiTurn>(chat)
        {
            new() { User = false, Text = "SEARCH: " + query },
            new() { User = true, Text = wiki != null
                ? $"هذا ما وجدته في ويكي اللعبة عن «{query}»:\n\n{wiki}\n\nالآن جاوب على سؤالي الأصلي اعتماداً على الصورة وعلى هذه المعلومات."
                : "لم أجد شيئاً في الويكي. جاوب على سؤالي الأصلي بأفضل ما تعرف، وقل إذا لم تكن متأكداً." },
        };
        return await Generate(s, key, SystemPrompt(game, spoiler, true, image, history), withWiki, onText, onStatus, ct);
    }

    /// <summary>Questions worth a look in the wiki: bosses, puzzles, items, secrets, or asking for it.</summary>
    static readonly Regex WikiWords = new(@"بوس|زعيم|boss|[أا]?لغ[اأ]?ز|[أا]حجي[ةه]|puzzle|ضعف|weak|غرض|[أا]غراض|سلاح|[أا]سلح[ةه]|item|weapon|build|بيلد|كنز|\b(ال)?سر\b|[أا]سرار|secret|نهاي[ةه]|ending|treasure|collectible|ويكي|wiki|دو+ّ?ر|[إا]بحث|search", RegexOptions.IgnoreCase);

    const int MaxHistory = 60000, MaxImages = 3;

    /// <summary>
    /// What goes along with a question: the conversation so far (the newest ~60,000 letters of it) with the last
    /// three screenshots, the older two made smaller, and notes saying which is which.
    /// </summary>
    static List<AiTurn> Prepare(List<AiTurn> chat)
    {
        int start = chat.Count, letters = 0;
        while (start > 0 && (start == chat.Count || letters + chat[start - 1].Text.Length <= MaxHistory)) letters += chat[--start].Text.Length;
        while (start < chat.Count - 1 && !chat[start].User) start++; // begins with the player
        var ready = new List<AiTurn>();
        int images = 0;
        for (int i = chat.Count - 1; i >= start; i--)
        {
            var t = chat[i];
            var copy = new AiTurn { User = t.User, Text = t.Text, When = t.When };
            if (t.HasImage)
            {
                var picture = images < MaxImages ? t.Picture() : null;
                if (picture != null && images > 0)
                    try { using var full = Drawing.Image.FromStream(new MemoryStream(picture)); picture = Jpeg(full, 1024, 75); } catch { picture = null; }
                copy.Image = picture;
                string when = t.When.ToString("yyyy-MM-dd HH:mm");
                copy.Text += picture == null ? $"\n[كانت مع هذا السؤال صورة، {when}]" : images == 0 ? $"\n[الصورة الأخيرة، {when}]" : $"\n[صورة قديمة، {when}]";
                if (picture != null) images++;
            }
            ready.Insert(0, copy);
        }
        return ready;
    }

    static readonly Regex MarkLine = new(@"^[\s*•\-`]*MARK\s*([?؟])?\s*:\s*\[?\s*(\d+(?:\.\d+)?)\s*,\s*(\d+(?:\.\d+)?)\s*,\s*(\d+(?:\.\d+)?)\s*,\s*(\d+(?:\.\d+)?)\s*\]?[\s:\-–]*(.*)$", RegexOptions.IgnoreCase);

    /// <summary>
    /// Splits an answer into its text and the places it pointed at. Safe on a half-written answer: a MARK line that
    /// is still arriving is hidden too.
    /// </summary>
    public static (string Text, List<AiMark> Marks) SplitMarks(string answer)
    {
        var marks = new List<AiMark>();
        var text = new List<string>();
        var lines = answer.Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string bare = lines[i].TrimStart(' ', '\t', '*', '•', '-', '`');
            if (!Regex.IsMatch(bare, @"^MARK\s*[?؟]?\s*:", RegexOptions.IgnoreCase))
            {
                if (i == lines.Length - 1 && bare != "" && ("MARK:".StartsWith(bare, StringComparison.Ordinal) || bare is "MARK?" or "MARK؟")) continue;
                text.Add(lines[i]);
                continue;
            }
            var m = MarkLine.Match(lines[i]);
            if (!m.Success || marks.Count == 3) continue;
            double V(int g) => Math.Clamp(double.Parse(m.Groups[g].Value, System.Globalization.CultureInfo.InvariantCulture) / 1000, 0, 1);
            double top = V(2), left = V(3), bottom = V(4), right = V(5);
            // Inside out, or nearly the whole picture: it didn't really point at anything.
            if (bottom <= top || right <= left || (bottom - top) * (right - left) > 0.6) continue;
            marks.Add(new AiMark(left, top, right, bottom, m.Groups[6].Value.Trim(' ', '`', '*', '"', '«', '»'), !m.Groups[1].Success));
        }
        return (string.Join("\n", text).TrimEnd(), marks);
    }

    /// <summary>Just checks the key and the model with a tiny text request.</summary>
    public static async Task<string> Test(Settings s, CancellationToken ct)
    {
        string key = Key(s) ?? throw new InvalidOperationException(Tr("ما في مفتاح."));
        var chat = new List<AiTurn> { new() { User = true, Text = "قل «تمام» فقط." } };
        string a = await Generate(s, key, "جاوب بكلمة واحدة.", chat, _ => { }, _ => { }, ct);
        return Tf($"✓ شغّال ({ModelInUse ?? s.AiModel}): {a.Trim()}");
    }

    /// <summary>The model that answered last (after any fallback).</summary>
    public static string? ModelInUse { get; private set; }

    // ---------- choosing the model ----------

    static List<string>? _models;

    /// <summary>The models to offer before (or without) asking Google.</summary>
    public static List<string> KnownModels => _models ?? FallbackModels.ToList();

    /// <summary>
    /// The chat models this key can see, asked from Google once per run. Google doesn't say which of them are free.
    /// Falls back to the built-in list on any problem.
    /// </summary>
    public static async Task<List<string>> Models(Settings s)
    {
        if (_models != null || Key(s) is not { } key) return KnownModels;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{Api}/models?pageSize=1000");
            req.Headers.Add("x-goog-api-key", key);
            using var res = await Http.SendAsync(req, limit.Token);
            if (!res.IsSuccessStatusCode) return KnownModels;
            var root = JsonNode.Parse(await res.Content.ReadAsStringAsync(limit.Token));
            var found = (root?["models"] as JsonArray)?
                .Where(m => (m?["supportedGenerationMethods"] as JsonArray)?.Any(x => x?.ToString() == "generateContent") == true)
                .Select(m => m!["name"]!.ToString().Replace("models/", ""))
                // Text models only, and no dated duplicates (-001, -preview-09-2026).
                .Where(n => n.StartsWith("gemini-") && !Regex.IsMatch(n, @"tts|image|audio|live|embed|robot|computer|customtools|transcribe|banana|omni|latest|-\d{3}$|-\d{2}-\d{2,4}$"))
                .Distinct().ToList();
            if (found == null || found.Count == 0) return KnownModels;
            return _models = FallbackModels.Where(found.Contains).Concat(found.Except(FallbackModels).OrderByDescending(n => n)).ToList();
        }
        catch { return KnownModels; }
    }

    /// <summary>Uses this model from now on; null = automatic, whichever answers first.</summary>
    public static void Pick(Settings s, string? model)
    {
        s.AiAutoModel = model == null;
        if (model != null) s.AiModel = model;
        s.Save();
    }

    /// <summary>Test runs only: timing of each step.</summary>
    public static Action<string>? Trace;

    /// <summary>How long a model may stay silent before giving up on it, and how long a started answer may stall.</summary>
    static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(25), StallWait = TimeSpan.FromSeconds(20);
    /// <summary>On "automatic": a model silent for this long gets the next one racing beside it.</summary>
    static readonly TimeSpan HeadStart = TimeSpan.FromSeconds(5);
    const int TimedOut = 598;

    /// <summary>Models that were overloaded, silent or out of quota, and until when to try them last.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _resting = new();

    /// <summary>
    /// Gets an answer from the chosen model, or from the next one when it fails. On "automatic" a slow model doesn't
    /// hold things up: the next one starts beside it, and whichever writes first carries on while the others stop.
    /// </summary>
    static async Task<string> Generate(Settings s, string key, string system, List<AiTurn> chat, Action<string> onText, Action<string> onStatus, CancellationToken ct)
    {
        string chosen = string.IsNullOrWhiteSpace(s.AiModel) ? DefaultModel : s.AiModel.Trim();
        bool auto = s.AiAutoModel;
        bool Resting(string m) => _resting.TryGetValue(m, out var until) && until > DateTime.UtcNow;
        var fallback = FallbackModels.OrderBy(m => Resting(m) ? 1 : 0); // stable: keeps the order otherwise
        var queue = new Queue<string>(auto ? fallback : new[] { chosen }.Concat(fallback).Distinct());

        string? winner = null;
        var gate = new object();
        bool startedOver = false;
        var running = new Dictionary<Task<string>, (string Model, CancellationTokenSource Cts)>();
        GeminiError? last = null;
        void Start()
        {
            string model = queue.Dequeue();
            var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var task = Attempt(key, model, system, chat, t =>
            {
                lock (gate)
                {
                    if (cts.IsCancellationRequested) return;
                    winner ??= model;
                    if (winner == model) onText(t);
                }
            }, cts.Token);
            running[task] = (model, cts);
        }
        try
        {
            Start();
            while (running.Count > 0)
            {
                var any = Task.WhenAny(running.Keys);
                if (auto && winner == null && queue.Count > 0)
                {
                    if (await Task.WhenAny(any, Task.Delay(HeadStart, ct)) != any)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (winner == null) Start();
                        continue;
                    }
                }
                var done = await any;
                var (model, cts) = running[done];
                running.Remove(done);
                cts.Dispose();
                try
                {
                    string r = await done;
                    if (winner != null && winner != model) continue; // someone else is already writing
                    ModelInUse = model;
                    _resting.TryRemove(model, out _);
                    // The ones it beat were too slow just now: next time start with this one (also for the wiki answer).
                    foreach (var (slow, _) in running.Values) _resting[slow] = DateTime.UtcNow.AddMinutes(10);
                    return r;
                }
                catch (GeminiError e)
                {
                    Trace?.Invoke($"  {model} failed: {e.Status} {Short(e.Message)}");
                    if (winner == model)
                    {
                        if (startedOver) throw new InvalidOperationException(Tr("انقطع الجواب بالنص. ") + Friendly(e));
                        // Broke off halfway: once, begin again with another model instead of leaving half an answer.
                        startedOver = true;
                        lock (gate)
                        {
                            foreach (var (task, r) in running)
                            {
                                if (!queue.Contains(r.Model)) queue.Enqueue(r.Model);
                                r.Cts.Cancel();
                                _ = task.ContinueWith(t => { _ = t.Exception; r.Cts.Dispose(); }, TaskScheduler.Default);
                            }
                            running.Clear();
                            winner = null;
                            onText(StartOver);
                        }
                        onStatus(Tr("انقطع الجواب، عم يعيده من موديل تاني…"));
                    }
                    if (winner != null) continue;
                    if (e.Status == 404) last ??= e;
                    else if (e.Status == 429 || e.Status >= 500) // busy, silent or out of its own quota: the next one may work
                    {
                        last = e;
                        _resting[model] = DateTime.UtcNow.AddMinutes(10);
                        if (queue.Count > 0 && !auto) onStatus(Tr("اللي اخترته مشغول، عم جرّب غيره…"));
                    }
                    else throw new InvalidOperationException(Friendly(e));
                    if (queue.Count > 0) Start();
                }
                catch (Exception e) when (e is HttpRequestException or IOException)
                {
                    if (winner != null && winner != model) continue;
                    throw new InvalidOperationException(Tr("انقطع الاتصال مع Google. تأكد من النت وجرّب كمان مرة."));
                }
            }
        }
        finally
        {
            foreach (var (task, r) in running) // the slower ones, or all of them when stopped
            {
                r.Cts.Cancel();
                _ = task.ContinueWith(t => { _ = t.Exception; r.Cts.Dispose(); }, TaskScheduler.Default);
            }
        }
        if (last == null || last.Status != 404) throw new InvalidOperationException(last == null ? Tr("ما وصل جواب.") : Friendly(last));
        // generateContent didn't know any model: try the newer Interactions endpoint once.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(40));
        try { string r = await Interactions(key, chosen, system, chat, limit.Token); onText(r); ModelInUse = chosen; return r; }
        catch (GeminiError e) { throw new InvalidOperationException(Friendly(e)); }
        catch (Exception) when (!ct.IsCancellationRequested) { throw new InvalidOperationException(Friendly(last)); }
    }

    /// <summary>One model; asks again without the thinking setting if it doesn't know it.</summary>
    static async Task<string> Attempt(string key, string model, string system, List<AiTurn> chat, Action<string> onText, CancellationToken ct)
    {
        try { return await Stream(key, model, system, chat, true, onText, ct); }
        catch (GeminiError e) when (e.Status == 400 && e.Message.Contains("think", StringComparison.OrdinalIgnoreCase)) { }
        return await Stream(key, model, system, chat, false, onText, ct);
    }

    sealed class GeminiError : Exception
    {
        public int Status;
        public GeminiError(int status, string msg) : base(msg) { Status = status; }
    }

    static string Friendly(GeminiError e) => e.Status switch
    {
        400 when e.Message.Contains("API_KEY", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("API key", StringComparison.OrdinalIgnoreCase)
            => Tr("المفتاح غلط أو انمسح. اعمل واحد جديد من aistudio.google.com وحطه بالإعدادات."),
        401 or 403 => Tr("جيميناي رفض المفتاح (ما إله صلاحية أو المنطقة مو مدعومة): ") + Short(e.Message),
        429 => Tr("خلص الحد المجاني لهلق. استنى شوي (أو لبكرا) وجرّب، أو اختار موديل تاني بالإعدادات."),
        404 => Tr("الموديل مو موجود: ") + Short(e.Message),
        TimedOut => Tr("جيميناي ما عم يرد هلق (جرّبت كذا موديل). جرّب كمان شوي."),
        >= 500 => Tr("سيرفرات جيميناي معلّقة هلق، جرّب كمان شوي."),
        _ => Tf($"جيميناي رجّع خطأ {e.Status}: ") + Short(e.Message),
    };

    static string Short(string m) => m.Length > 200 ? m[..200] + "…" : m;

    static JsonObject Body(string system, List<AiTurn> chat, bool thinking)
    {
        var contents = new JsonArray();
        for (int i = 0; i < chat.Count; i++)
        {
            var t = chat[i];
            var parts = new JsonArray();
            if (t.Text != "") parts.Add(new JsonObject { ["text"] = t.Text });
            if (t.Image != null) parts.Add(new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = "image/jpeg", ["data"] = Convert.ToBase64String(t.Image) } });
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

    /// <summary>One streamed request. Silence longer than the limits becomes an error instead of waiting forever.</summary>
    static async Task<string> Stream(string key, string model, string system, List<AiTurn> chat, bool thinking, Action<string> onText, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(FirstWait);
        try { return await StreamCore(key, model, system, chat, thinking, onText, limit); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new GeminiError(TimedOut, "no answer in time"); }
    }

    static async Task<string> StreamCore(string key, string model, string system, List<AiTurn> chat, bool thinking, Action<string> onText, CancellationTokenSource limit)
    {
        var ct = limit.Token;
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Api}/models/{model}:streamGenerateContent?alt=sse")
        {
            Content = new StringContent(Body(system, chat, thinking).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-goog-api-key", key);
        var t0 = System.Diagnostics.Stopwatch.StartNew();
        Trace?.Invoke($"→ {model} thinking={thinking}");
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        Trace?.Invoke($"  headers {(int)res.StatusCode} after {t0.ElapsedMilliseconds} ms");
        if (!res.IsSuccessStatusCode) throw new GeminiError((int)res.StatusCode, ErrorText(await res.Content.ReadAsStringAsync(ct)));

        var all = new StringBuilder();
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct), Encoding.UTF8);
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) != null)
        {
            if (!line.StartsWith("data:")) continue;
            limit.CancelAfter(StallWait);
            Trace?.Invoke($"  data {line.Length} chars at {t0.ElapsedMilliseconds} ms");
            JsonNode? node;
            try { node = JsonNode.Parse(line[5..].Trim()); } catch { continue; }
            if (node?["error"] is JsonNode err) throw new GeminiError(err["code"]?.GetValue<int>() ?? 500, err["message"]?.GetValue<string>() ?? "");
            if (node?["promptFeedback"]?["blockReason"] is JsonNode block && all.Length == 0)
                throw new GeminiError(400, Tr("جيميناي رفض يجاوب على هالسؤال (") + block + ")");
            var parts = node?["candidates"]?[0]?["content"]?["parts"] as JsonArray;
            if (parts == null) continue;
            foreach (var p in parts)
            {
                if (p?["thought"]?.GetValueKind() == JsonValueKind.True) continue;
                if (p?["text"]?.GetValue<string>() is { Length: > 0 } t) { all.Append(t); onText(t); }
            }
        }
        return all.Length > 0 ? all.ToString() : throw new GeminiError(500, "empty answer");
    }

    /// <summary>Google's newer endpoint, as a fallback; not streamed. The whole chat goes as one transcript.</summary>
    static async Task<string> Interactions(string key, string model, string system, List<AiTurn> chat, CancellationToken ct)
    {
        var transcript = new StringBuilder();
        foreach (var t in chat) transcript.Append(t.User ? "اللاعب: " : "أنت: ").AppendLine(t.Text);
        var input = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = transcript.ToString() });
        foreach (var img in chat.Select(t => t.Image).OfType<byte[]>())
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
        return sb.Length > 0 ? sb.ToString() : throw new GeminiError(500, Tr("جواب فاضي"));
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
