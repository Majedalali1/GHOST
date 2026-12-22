using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GameHUD;

/// <summary>One line of the chat with the game assistant.</summary>
public sealed class AiTurn
{
    public bool User { get; set; }
    public string Text { get; set; } = "";
    public DateTime When { get; set; } = DateTime.Now;
    /// <summary>The screenshot's file in the chat's folder, once saved.</summary>
    public string? ImageFile { get; set; }
    public string? Model { get; set; }
    public List<AiMark>? Marks { get; set; }

    /// <summary>The screenshot while it isn't on disk yet.</summary>
    [JsonIgnore] public byte[]? Image;
    [JsonIgnore] public string? Dir;
    [JsonIgnore] public bool HasImage => Image != null || ImageFile != null;

    /// <summary>The screenshot's bytes, from memory or from disk; null when there's none (any more).</summary>
    public byte[]? Picture()
    {
        if (Image != null) return Image;
        if (ImageFile == null || Dir == null) return null;
        try { return File.ReadAllBytes(Path.Combine(Dir, Path.GetFileName(ImageFile))); } catch { return null; }
    }
}

/// <summary>A place the assistant pointed at in the screenshot; all values are 0–1 of the picture. Not sure = it was guessing.</summary>
public sealed record AiMark(double Left, double Top, double Right, double Bottom, string Label, bool Sure = true);

/// <summary>Everything said about one game.</summary>
public sealed class AiChat
{
    public string Game { get; set; } = "";
    public string Exe { get; set; } = "";
    public List<AiTurn> Turns { get; set; } = new();
    [JsonIgnore] public string Dir = "";
}

public sealed record AiChatInfo(string Dir, string Game, int Questions, DateTime Last, long Size);

/// <summary>
/// The assistant's conversations, one folder per game (chat.json + the screenshots), kept until they're deleted from
/// the program. Only read when the assistant or its page opens, only written after an answer.
/// </summary>
public static class AiChats
{
    /// <summary>Test runs keep their chats elsewhere.</summary>
    public static string? TestRoot = Environment.GetEnvironmentVariable("GAMEHUD_CHATS");

    public static string Root => TestRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameHUD", "chats");

    static readonly object Gate = new();
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Programs that run many different games: their name says nothing about which one.</summary>
    static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase)
    { "", "game", "java", "javaw", "nw", "launcher", "start", "main", "app", "application", "client", "retroarch", "dolphin", "pcsx2", "pcsx2-qt", "rpcs3", "ppsspp", "ryujinx", "duckstation", "xenia", "cemu", "scummvm", "dosbox" };

    static string Plain(string exe) => Path.GetFileNameWithoutExtension(exe ?? "");

    /// <summary>The game's chat, or a new empty one. Found by the game's name, or by its program when the title changed.</summary>
    public static AiChat Load(string game, string exe)
    {
        lock (Gate)
        {
            var all = Folders().Select(Read).OfType<AiChat>().ToList();
            var chat = all.FirstOrDefault(c => string.Equals(c.Game.Trim(), game.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? (Shared.Contains(Plain(exe)) ? null : all.FirstOrDefault(c => string.Equals(Plain(c.Exe), Plain(exe), StringComparison.OrdinalIgnoreCase)));
            return chat ?? new AiChat { Game = game.Trim(), Exe = exe, Dir = NewDir(game) };
        }
    }

    public static AiChat? Open(string dir) { lock (Gate) return Read(dir); }

    static IEnumerable<string> Folders() => Directory.Exists(Root) ? Directory.EnumerateDirectories(Root).ToList() : Enumerable.Empty<string>();

    static string NewDir(string game)
    {
        string name = Regex.Replace(game, @"[\\/:*?""<>|\x00-\x1f]", " ");
        name = Regex.Replace(name, @"\s+", " ").Trim(' ', '.');
        if (name.Length > 60) name = name[..60].Trim(' ', '.');
        if (name == "" || Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)$", RegexOptions.IgnoreCase)) name = "game " + name;
        string dir = Path.Combine(Root, name);
        for (int i = 2; Directory.Exists(dir); i++) dir = Path.Combine(Root, $"{name} ({i})");
        return dir;
    }

    static AiChat? Read(string dir)
    {
        string file = Path.Combine(dir, "chat.json");
        if (!File.Exists(file)) return null;
        try
        {
            var chat = JsonSerializer.Deserialize<AiChat>(File.ReadAllText(file), Json)!;
            chat.Dir = dir;
            foreach (var t in chat.Turns) t.Dir = dir;
            return chat;
        }
        catch (JsonException)
        {
            // Unreadable: put it aside instead of writing over it.
            try { File.Move(file, Path.Combine(dir, $"chat damaged {DateTime.Now:yyyy-MM-dd HHmmss}.json")); } catch { }
            return null;
        }
        catch { return null; }
    }

    /// <summary>Writes the chat and its new screenshots; returns what went wrong, or null.</summary>
    public static string? Save(AiChat chat, List<AiTurn> turns)
    {
        if (Settings.NoSave && TestRoot == null) return null;
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(chat.Dir);
                foreach (var t in turns)
                {
                    t.Dir = chat.Dir;
                    if (t.Image == null) continue;
                    string name = $"{t.When:yyyy-MM-dd_HHmmss_fff}.jpg";
                    File.WriteAllBytes(Path.Combine(chat.Dir, name), t.Image);
                    t.ImageFile = name;
                    t.Image = null; // read back from disk when it's needed again
                }
                string file = Path.Combine(chat.Dir, "chat.json"), temp = file + ".new";
                File.WriteAllText(temp, JsonSerializer.Serialize(new AiChat { Game = chat.Game, Exe = chat.Exe, Turns = turns }, Json));
                File.Move(temp, file, true); // whole or not at all
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
    }

    /// <summary>Adds a chat from a backup to the one of the same game: only what isn't there yet. Returns how many messages came in.</summary>
    public static int Merge(AiChat from, Func<string, byte[]?> picture)
    {
        lock (Gate)
        {
            string game = (from.Game ?? "").Trim();
            var chat = Folders().Select(Read).OfType<AiChat>().FirstOrDefault(c => string.Equals(c.Game.Trim(), game, StringComparison.OrdinalIgnoreCase))
                ?? new AiChat { Game = game, Exe = from.Exe ?? "", Dir = NewDir(game) };
            var have = chat.Turns.Select(t => (t.When, t.User, t.Text)).ToHashSet();
            var fresh = (from.Turns ?? new()).Where(t => t != null && have.Add((t.When, t.User, t.Text))).ToList();
            if (fresh.Count == 0) return 0;
            foreach (var t in fresh)
            {
                t.Image = t.ImageFile == null ? null : picture(t.ImageFile);
                t.ImageFile = null; // gets its name when it's saved here
            }
            if (Save(chat, chat.Turns.Concat(fresh).OrderBy(t => t.When).ToList()) is { } error) throw new IOException(error);
            return fresh.Count;
        }
    }

    public static List<AiChatInfo> List()
    {
        lock (Gate)
            return Folders().Select(d => (Dir: d, Chat: Read(d))).Where(x => x.Chat != null)
                .Select(x => new AiChatInfo(x.Dir, x.Chat!.Game, x.Chat.Turns.Count(t => t.User), x.Chat.Turns.Count > 0 ? x.Chat.Turns[^1].When : DateTime.MinValue,
                    new DirectoryInfo(x.Dir).EnumerateFiles().Sum(f => f.Length)))
                .OrderByDescending(x => x.Last).ToList();
    }

    /// <summary>Deletes one game's chat for good. Only ever a folder directly inside the chats folder.</summary>
    public static void Delete(string dir)
    {
        lock (Gate)
        {
            if (!string.Equals(Path.GetFullPath(Path.GetDirectoryName(dir)!), Path.GetFullPath(Root), StringComparison.OrdinalIgnoreCase)) return;
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
