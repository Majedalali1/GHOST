using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GameHUD;

public sealed record BackupInfo(DateTime When, string Version, string Board, string Gpu, int Chats, int Plays, int Themes);

/// <summary>
/// One file (a zip) with everything GameHUD knows: settings, themes, play time, sessions and the assistant's chats.
/// Left out: what belongs to this PC or is secret (the Gemini key, the phone link and its code, proxy settings).
/// Restoring replaces the settings and only ever adds to the history: no chat or play time is lost by it.
/// It's applied when GameHUD starts, before anything has read those files.
/// </summary>
public static class Backup
{
    public const string Extension = ".gamehud";
    const int Format = 1;
    const string Settings_ = "settings.json", About = "about.json";
    static readonly string[] History = { "playtime.json", "sessions.json", "speedtests.json" };
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Never in the file, and never taken from one.</summary>
    static readonly HashSet<string> ThisPc = new()
    {
        "AiKey", "AiWikis", "PhoneEnabled", "PhonePort", "PhoneToken", "PhoneRemote", "PhoneControl", "PhonePin", "SavedProxy", "DualNetEnabled",
        "ShutdownWhenDone", "FirstRun", "SkipVersion", "LastWeeklyReport", "LastGpuDriver", "GpuDriverChangedAt", "WidgetLeft", "WidgetTop", "RecentGames",
    };

    /// <summary>Clocks and fan speeds: only onto the same card and board.</summary>
    static bool IsHardware(string key) => key.StartsWith("Gpu") || key.StartsWith("BoardFan");

    static string Pending(string dir) => Path.Combine(dir, "restore-pending" + Extension);
    static string PendingNote(string dir) => Path.Combine(dir, "restore-pending.json");
    /// <summary>The settings as they were before the last restore.</summary>
    public static string Before(string dir) => Path.Combine(dir, "before-restore" + Extension);

    // ---------- making one ----------

    /// <summary>Writes the backup; throws when it can't. Slow with many screenshots: not on the UI thread.</summary>
    public static void Create(string file, string dir, string board, string gpu, bool chats = true)
    {
        string temp = file + ".tmp";
        try
        {
            using (var zip = new ZipArchive(File.Create(temp), ZipArchiveMode.Create))
            {
                var settings = ReadObject(Path.Combine(dir, Settings_)) ?? new JsonObject();
                foreach (var key in ThisPc) settings.Remove(key);
                Put(zip, Settings_, Encoding.UTF8.GetBytes(settings.ToJsonString(Json)));
                int plays = 0, talks = 0;
                foreach (var name in History)
                    if (ReadArray(Path.Combine(dir, name)) is { } list)
                    {
                        Put(zip, name, Encoding.UTF8.GetBytes(list.ToJsonString(Json)));
                        if (name == History[0]) plays = list.Count;
                    }
                if (chats)
                    foreach (var info in AiChats.List())
                    {
                        if (AiChats.Open(info.Dir) is not { } chat) continue;
                        string folder = $"chats/{++talks}/";
                        Put(zip, folder + "chat.json", JsonSerializer.SerializeToUtf8Bytes(chat, Json));
                        foreach (var t in chat.Turns)
                            if (t.ImageFile != null && t.Picture() is { } jpg) Put(zip, folder + Path.GetFileName(t.ImageFile), jpg, false);
                    }
                Put(zip, About, JsonSerializer.SerializeToUtf8Bytes(new JsonObject
                {
                    ["App"] = "GameHUD", ["Format"] = Format, ["When"] = DateTime.Now, ["Version"] = Updater.Current.ToString(3), ["Board"] = board, ["Gpu"] = gpu,
                    ["Chats"] = talks, ["Plays"] = plays, ["Themes"] = (settings["MyThemes"] as JsonArray)?.Count ?? 0,
                }, Json));
            }
            File.Move(temp, file, true); // whole or not at all
        }
        catch { try { File.Delete(temp); } catch { } throw; }
    }

    static void Put(ZipArchive zip, string name, byte[] data, bool pack = true)
    {
        using var s = zip.CreateEntry(name, pack ? CompressionLevel.Optimal : CompressionLevel.NoCompression).Open();
        s.Write(data);
    }

    // ---------- looking at one ----------

    /// <summary>What's in the file, or why it can't be used. Everything in it is read once, so a damaged one is found here.</summary>
    public static (BackupInfo? Info, string? Error) Check(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            if (Parse(zip, About) is not JsonObject about || (string?)about["App"] != "GameHUD") return (null, Tr("هالملف مو نسخة احتياطية من GameHUD."));
            if ((int)about["Format"]! > Format) return (null, Tr("هالنسخة معمولة بإصدار أجدد من GameHUD. حدّث البرنامج أول."));
            if (Parse(zip, Settings_) is not JsonObject settings || settings.Deserialize<Settings>() == null) return (null, Tr("الإعدادات اللي بالملف خربانة."));
            foreach (var name in History)
                if (zip.GetEntry(name) != null && Parse(zip, name) is not JsonArray) return (null, Tf($"الملف خربان ({name})."));
            foreach (var e in zip.Entries) Read(e);
            return (new((DateTime)about["When"]!, (string?)about["Version"] ?? "", (string?)about["Board"] ?? "", (string?)about["Gpu"] ?? "",
                (int?)about["Chats"] ?? 0, (int?)about["Plays"] ?? 0, (int?)about["Themes"] ?? 0), null);
        }
        catch (FileNotFoundException) { return (null, Tr("الملف مو موجود.")); }
        catch (UnauthorizedAccessException) { return (null, Tr("ما قدرت أقرأ الملف.")); }
        catch (Exception) { return (null, Tr("الملف خربان أو ناقص، أو مو نسخة احتياطية.")); }
    }

    static JsonNode? Parse(ZipArchive zip, string name) => zip.GetEntry(name) is { } e ? JsonNode.Parse(Read(e)) : null;

    const long MaxEntry = 64L << 20;

    static byte[] Read(ZipArchiveEntry e)
    {
        using var s = e.Open();
        using var m = new MemoryStream();
        var buf = new byte[81920];
        for (int n; (n = s.Read(buf)) > 0;)
        {
            if (m.Length + n > MaxEntry) throw new InvalidDataException("too big");
            m.Write(buf, 0, n);
        }
        var data = m.ToArray();
        // .NET doesn't compare the zip's checksums by itself: a bad USB stick would go unnoticed.
        if (data.Length != e.Length || Crc(data) != e.Crc32) throw new InvalidDataException("damaged");
        return data;
    }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i => { uint c = (uint)i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320 : c >> 1; return c; }).ToArray();

    static uint Crc(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ c >> 8;
        return ~c;
    }

    // ---------- putting one back ----------

    /// <summary>Sets the file aside for the next start, which <see cref="ApplyPending"/> then does.</summary>
    public static void Stage(string file, string dir, bool sameHardware)
    {
        Directory.CreateDirectory(dir);
        File.Copy(file, Pending(dir), true);
        File.WriteAllText(PendingNote(dir), new JsonObject { ["SameHardware"] = sameHardware }.ToJsonString());
    }

    /// <summary>At the start, before anything is loaded: puts a waiting backup in place. Returns what to tell the user, or null.</summary>
    public static string? ApplyPending(string dir)
    {
        string file = Pending(dir), note = PendingNote(dir);
        if (!File.Exists(file) || !File.Exists(note)) return null;
        try
        {
            if (Check(file).Error is { } error) return Tr("ما رجّعت شي: ") + error;
            bool same = (bool?)JsonNode.Parse(File.ReadAllText(note))?["SameHardware"] ?? false;
            return Apply(file, dir, same);
        }
        catch (Exception ex) { return Tr("ما كملت الترجيع: ") + ex.Message + Tr(" إعداداتك متل ما كانت."); }
        finally
        {
            // Once, whatever came of it: never again at every start.
            try { File.Delete(note); } catch { }
            try { File.Delete(file); } catch { }
        }
    }

    static string Apply(string file, string dir, bool sameHardware)
    {
        Create(Before(dir), dir, "", "", chats: false);
        using var zip = ZipFile.OpenRead(file);

        int added = 0;
        foreach (var name in History)
        {
            if (Parse(zip, name) is not JsonArray theirs) continue;
            string path = Path.Combine(dir, name);
            var mine = ReadArray(path) ?? new JsonArray();
            var all = Merge(name, mine, theirs);
            if (name == History[0]) added = all.Count - mine.Count;
            Write(path, all.ToJsonString(Json));
        }

        int turns = 0;
        foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("chats/") && e.Name == "chat.json").ToList())
        {
            var chat = JsonSerializer.Deserialize<AiChat>(Read(e));
            string folder = e.FullName[..^e.Name.Length];
            if (chat != null) turns += AiChats.Merge(chat, name => zip.GetEntry(folder + Path.GetFileName(name)) is { } p ? Read(p) : null);
        }

        // Settings last: if anything above failed, they're still the old ones.
        string mineFile = Path.Combine(dir, Settings_);
        var now = ReadObject(mineFile) ?? new JsonObject();
        var then = (JsonObject)Parse(zip, Settings_)!;
        bool skipped = false;
        foreach (var (key, value) in then.ToList())
        {
            if (ThisPc.Contains(key)) continue;
            if (IsHardware(key) && !sameHardware) { skipped = true; continue; }
            if (key == "InstalledAt" && (DateTime?)now[key] is { } a && (DateTime?)value is { } b && a < b) continue; // counting since the earlier one
            if (key == "MyThemes") { now[key] = MergeThemes(value as JsonArray, now[key] as JsonArray); continue; }
            now[key] = value?.DeepClone();
        }
        if (now.Deserialize<Settings>() == null) throw new InvalidDataException("settings");
        Write(mineFile, now.ToJsonString(Json));

        var said = new List<string> { Tr("✓ رجعت إعداداتك.") };
        if (turns > 0) said.Add(Tf($"انضاف {turns} رسالة من محادثات المساعد."));
        if (added > 0) said.Add(Tf($"انضاف {added} من سجل اللعب."));
        if (skipped) said.Add(Tr("إعدادات الكرت والمراوح ما رجّعتها، لأن القطع مو نفسها."));
        return string.Join(" ", said);
    }

    /// <summary>Both lists in one, each entry once.</summary>
    static JsonArray Merge(string name, JsonArray mine, JsonArray theirs)
    {
        // What makes an entry the same one: when it began (a stretch saved while still playing has an earlier end).
        string Key(JsonNode? n) => name switch
        {
            "playtime.json" => (string?)n!["S"] ?? "",
            "sessions.json" => (string?)n!["Start"] + "|" + (string?)n["Exe"],
            _ => (string?)n!["At"] ?? "",
        };
        DateTime At(JsonNode? n) => (DateTime?)n![name switch { "playtime.json" => "S", "sessions.json" => "Start", _ => "At" }] ?? default;
        DateTime End(JsonNode? n) => name == "playtime.json" ? (DateTime?)n!["E"] ?? default : default;
        var all = mine.Concat(theirs).Where(n => n is JsonObject).GroupBy(Key).Select(g => g.OrderByDescending(End).First());
        // Each file keeps its own order.
        bool newestFirst = mine.Count > 1 ? At(mine[0]) > At(mine[^1]) : theirs.Count > 1 && At(theirs[0]) > At(theirs[^1]);
        all = newestFirst ? all.OrderByDescending(At) : all.OrderBy(At);
        return new JsonArray(all.Select(n => n!.DeepClone()).ToArray());
    }

    /// <summary>The backup's themes and those made since; two different ones of the same name both stay.</summary>
    static JsonArray MergeThemes(JsonArray? then, JsonArray? now)
    {
        var all = new List<UserTheme>();
        foreach (var n in (then ?? new()).Concat(now ?? new()))
            if (n?.Deserialize<UserTheme>()?.Clean() is { } t && !all.Any(x => x.Name == t.Name && x.SameColors(t))) all.Add(t.Copy(Themes.FreeName(t.Name, all)));
        return new JsonArray(all.Select(t => JsonSerializer.SerializeToNode(t)).ToArray());
    }

    static JsonObject? ReadObject(string path) => File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null;
    static JsonArray? ReadArray(string path)
    {
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonArray : null; }
        catch (JsonException) { return null; }
    }

    static void Write(string path, string text)
    {
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, true);
    }
}
