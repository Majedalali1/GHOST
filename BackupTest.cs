using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace GameHUD;

public partial class App
{
    /// <summary>--backuptest: makes, reads and restores backups of made-up data in an empty folder. The real files aren't touched.</summary>
    void BackupTest(string root)
    {
        Settings.NoSave = true;
        var log = new List<string>();
        void Check(string what, bool ok, string more = "") => log.Add($"{(ok ? "ok  " : "FAIL")} {what} {more}");
        var oldRoot = AiChats.TestRoot;
        try
        {
            Directory.CreateDirectory(root);
            if (Directory.EnumerateFileSystemEntries(root).Any()) throw new Exception("the folder must be empty");
            string old = Path.Combine(root, "old"), pc = Path.Combine(root, "new"), file = Path.Combine(root, "x" + Backup.Extension);
            var t0 = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Local);

            void Fill(string dir, Settings s, PlayLog.Entry[] plays, (string Exe, DateTime Start)[] sessions, (string Game, string Q, string A, DateTime At, byte[]? Jpg)[] chats)
            {
                Directory.CreateDirectory(dir);
                AiChats.TestRoot = Path.Combine(dir, "chats");
                File.WriteAllText(Path.Combine(dir, "settings.json"), JsonSerializer.Serialize(s));
                File.WriteAllText(Path.Combine(dir, "playtime.json"), JsonSerializer.Serialize(plays));
                File.WriteAllText(Path.Combine(dir, "sessions.json"), JsonSerializer.Serialize(sessions.Select(x => new SessionStats { Game = x.Exe, Exe = x.Exe, Start = x.Start, End = x.Start.AddHours(1) })));
                foreach (var g in chats.GroupBy(c => c.Game))
                {
                    var chat = AiChats.Load(g.Key, g.Key + ".exe");
                    AiChats.Save(chat, g.SelectMany(c => new[] { new AiTurn { User = true, Text = c.Q, When = c.At, Image = c.Jpg }, new AiTurn { Text = c.A, When = c.At.AddSeconds(5), Marks = new() { new(0.1, 0.2, 0.3, 0.4, "باب") } } }).ToList());
                }
            }
            Settings Read(string dir) => JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(dir, "settings.json")))!;
            List<PlayLog.Entry> Plays(string dir) => JsonSerializer.Deserialize<List<PlayLog.Entry>>(File.ReadAllText(Path.Combine(dir, "playtime.json")))!;
            string? Restore(string from, string dir, bool same) { AiChats.TestRoot = Path.Combine(dir, "chats"); Backup.Stage(from, dir, same); return Backup.ApplyPending(dir); }

            byte[] jpgA = Enumerable.Range(0, 90000).Select(i => (byte)(i * 7)).ToArray(), jpgB = Enumerable.Range(0, 5000).Select(i => (byte)(i * 3)).ToArray();
            var a = new Settings { AiKey = "SECRETKEY-A", PhoneToken = "secrettokena", PhonePin = "111222", PhoneEnabled = true, Scale = 1.4, FpsWarn = 90, Corner = "TopRight", GpuActive = 2, GpuApplyAtStart = true, GpuGameProfile = 2, BoardFanControl = true,
                InstalledAt = t0.AddYears(-1), ThemeDark = new() { ["Accent"] = "#22C55E" }, MyThemes = new() { new() { Name = "أخضر", Dark = new() { ["Accent"] = "#22C55E" } }, new() { Name = "مشترك", Dark = new() { ["Bg"] = "#111111" } } } };
            Fill(old, a, new PlayLog.Entry[] { new() { G = "Phantom", S = t0, E = t0.AddHours(2) }, new() { G = "Elden", S = t0.AddDays(1), E = t0.AddDays(1).AddHours(1) } },
                new[] { ("elden.exe", t0.AddDays(1)), ("phantom.exe", t0) }, // newest first, as the app writes it
                new[] { ("Phantom Blade Zero", "وين روح؟", "شرقاً", t0, (byte[]?)jpgA), ("Phantom Blade Zero", "شو هاد؟", "باب", t0.AddMinutes(9), null), ("ELDEN: RING", "بوس", "نار", t0.AddDays(1), jpgB) });
            Backup.Create(file, old, "ROG B850", "RTX 5070");

            var (info, error) = Backup.Check(file);
            Check("read back", error == null && info is { Board: "ROG B850", Gpu: "RTX 5070", Chats: 2, Plays: 2, Themes: 2 }, info?.ToString() ?? error!);
            using (var zip = ZipFile.OpenRead(file))
            {
                string all = string.Join("\n", zip.Entries.Where(e => e.Name.EndsWith(".json")).Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); }));
                Check("no key, link or code inside", !all.Contains("SECRETKEY") && !all.Contains("secrettoken") && !all.Contains("111222") && !all.Contains("AiKey") && !all.Contains("PhonePin"));
            }

            // A PC that was set up anew: its own key, a little play and one more message to the same game.
            var b = new Settings { AiKey = "SECRETKEY-B", PhoneToken = "secrettokenb", PhonePin = "333444", InstalledAt = t0.AddDays(10), GpuActive = -1, MyThemes = new() { new() { Name = "جديد", Dark = new() { ["Accent"] = "#FF0000" } }, new() { Name = "مشترك", Dark = new() { ["Bg"] = "#222222" } } } };
            void FillNew(string dir) => Fill(dir, b, new PlayLog.Entry[] { new() { G = "Elden", S = t0.AddDays(1), E = t0.AddDays(1).AddMinutes(20) }, new() { G = "Phantom", S = t0.AddDays(12), E = t0.AddDays(12).AddHours(1) } },
                new[] { ("phantom.exe", t0.AddDays(12)) }, new[] { ("Phantom Blade Zero", "ليش ما في علامة؟", "لأنك وصلت", t0.AddDays(12), (byte[]?)jpgB) });
            FillNew(pc);
            string? said = Restore(file, pc, true);
            var s = Read(pc);
            Check("settings are back", s.Scale == 1.4 && s.FpsWarn == 90 && s.Corner == "TopRight" && s.ThemeDark["Accent"] == "#22C55E" && s.InstalledAt == a.InstalledAt, said ?? "");
            Check("this PC's key and phone link stay", s.AiKey == "SECRETKEY-B" && s.PhoneToken == "secrettokenb" && s.PhonePin == "333444" && !s.PhoneEnabled);
            Check("same card: its profile is back", s.GpuActive == 2 && s.GpuApplyAtStart && s.BoardFanControl);
            Check("themes of both", s.MyThemes.Count == 4 && s.MyThemes.Select(x => x.Name).SequenceEqual(new[] { "أخضر", "مشترك", "جديد", "مشترك (2)" }), string.Join("، ", s.MyThemes.Select(x => x.Name)));
            var p = Plays(pc);
            Check("play time of both, nothing twice", p.Count == 3 && p[0].S == t0 && p[2].S == t0.AddDays(12) && Math.Abs(p.Sum(x => (x.E - x.S).TotalHours) - 4) < 0.001, $"{p.Count}, {p.Sum(x => (x.E - x.S).TotalHours):0.00} h");
            var h = JsonSerializer.Deserialize<List<SessionStats>>(File.ReadAllText(Path.Combine(pc, "sessions.json")))!;
            Check("sessions newest first", h.Count == 3 && h[0].Start > h[1].Start && h[1].Start > h[2].Start);
            var chatsNow = AiChats.List();
            var pbz = AiChats.Load("Phantom Blade Zero", "");
            Check("chats of both", chatsNow.Count == 2 && pbz.Turns.Count == 6 && pbz.Turns[0].Text == "وين روح؟" && pbz.Turns[4].Text == "ليش ما في علامة؟", $"{chatsNow.Count}, {pbz.Turns.Count}");
            Check("with their pictures", pbz.Turns[0].Picture()?.SequenceEqual(jpgA) == true && pbz.Turns[4].Picture()?.SequenceEqual(jpgB) == true && AiChats.Load("ELDEN: RING", "").Turns[0].Picture()?.SequenceEqual(jpgB) == true && pbz.Turns[1].Marks?.Count == 1);
            Check("nothing left waiting", Backup.ApplyPending(pc) == null && !Directory.EnumerateFiles(pc, "*pending*").Any() && !Directory.EnumerateFiles(pc, "*.tmp").Any());

            Restore(file, pc, true);
            Check("twice changes nothing more", Plays(pc).Count == 3 && AiChats.Load("Phantom Blade Zero", "").Turns.Count == 6 && Read(pc).MyThemes.Count == 4);

            FillNew(Path.Combine(root, "undo"));
            Restore(file, Path.Combine(root, "undo"), true);
            Restore(Backup.Before(Path.Combine(root, "undo")), Path.Combine(root, "undo"), true);
            s = Read(Path.Combine(root, "undo"));
            Check("and back to before", s.Scale == 1.0 && s.GpuActive == -1 && s.ThemeDark.Count == 0 && s.AiKey == "SECRETKEY-B" && Plays(Path.Combine(root, "undo")).Count == 3 && AiChats.Load("Phantom Blade Zero", "").Turns.Count == 6);

            string other = Path.Combine(root, "other");
            FillNew(other);
            said = Restore(file, other, false);
            s = Read(other);
            Check("another card: no clocks or fans", s.GpuActive == -1 && !s.GpuApplyAtStart && s.GpuGameProfile == -1 && !s.BoardFanControl && s.Scale == 1.4, said ?? "");

            string bare = Path.Combine(root, "bare");
            Directory.CreateDirectory(bare);
            said = Restore(file, bare, true);
            Check("onto a PC with nothing yet", Read(bare).Scale == 1.4 && Read(bare).AiKey == "" && Plays(bare).Count == 2 && AiChats.List().Count == 2, said ?? "");

            // Files that must not get in.
            string bad = Path.Combine(root, "bad" + Backup.Extension), victim = Path.Combine(root, "victim");
            FillNew(victim);
            string Snapshot() => string.Join("|", Directory.EnumerateFiles(victim, "*", SearchOption.AllDirectories).Where(f => !f.Contains("pending") && !f.Contains("before-restore")).OrderBy(f => f).Select(f => f + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));
            void Refused(string what, Action make)
            {
                File.Delete(bad); make();
                string was = Snapshot(), e = Backup.Check(bad).Error ?? "(accepted)";
                Restore(bad, victim, true);
                Check(what, e != "(accepted)" && Snapshot() == was, e);
            }
            void Zip(params (string Name, string Text)[] entries) { using var z = new ZipArchive(File.Create(bad), ZipArchiveMode.Create); foreach (var (n, t) in entries) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write(t); } }
            const string about = "{\"App\":\"GameHUD\",\"Format\":1,\"When\":\"2026-12-01T00:00:00\"}";
            Refused("not a zip", () => File.WriteAllText(bad, "hello"));
            Refused("cut in half", () => File.WriteAllBytes(bad, File.ReadAllBytes(file)[..(int)(new FileInfo(file).Length / 2)]));
            Refused("one byte changed", () => { var x = File.ReadAllBytes(file); x[x.Length / 2] ^= 0xFF; File.WriteAllBytes(bad, x); });
            Refused("another zip", () => Zip(("readme.txt", "x")));
            Refused("from a newer GameHUD", () => Zip(("about.json", about.Replace("1,", "9,")), ("settings.json", "{}")));
            Refused("broken settings", () => Zip(("about.json", about), ("settings.json", "{\"Scale\":\"big\"}")));
            Refused("settings that aren't", () => Zip(("about.json", about), ("settings.json", "[1]")));
            // Names that point elsewhere: nothing is ever unpacked by its name.
            File.Delete(bad);
            Zip(("about.json", about), ("settings.json", "{\"AiKey\":\"evil\",\"Scale\":1.2}"), ("../../evil.txt", "x"), ("chats/../../evil/chat.json", "{\"Game\":\"..\\\\..\\\\evil\",\"Turns\":[{\"User\":true,\"Text\":\"q\",\"When\":\"2026-12-01T00:00:00\",\"ImageFile\":\"..\\\\..\\\\evil.exe\"}]}"), ("chats/../../evil/evil.exe", "MZ"));
            var outside = Directory.EnumerateFileSystemEntries(root).ToHashSet();
            said = Restore(bad, victim, true);
            Check("tricky names stay inside", Directory.EnumerateFileSystemEntries(root).ToHashSet().SetEquals(outside) && !Directory.EnumerateFiles(root, "*evil*.exe", SearchOption.AllDirectories).Any() && !Directory.EnumerateFiles(root, "evil.txt", SearchOption.AllDirectories).Any()
                && Directory.EnumerateDirectories(Path.Combine(victim, "chats")).Count() == 2 && Read(victim).AiKey == "SECRETKEY-B" && Read(victim).Scale == 1.2, said ?? "");
        }
        catch (Exception ex) { log.Add("FAIL " + ex); }
        AiChats.TestRoot = oldRoot;
        try
        {
            // This PC's real files, only read: into a backup and out again somewhere else, whole.
            string real = Path.Combine(root, "real" + Backup.Extension), here = Path.Combine(root, "real");
            Directory.CreateDirectory(here);
            Backup.Create(real, Settings.Dir, "a", "b");
            var (info, error) = Backup.Check(real);
            AiChats.TestRoot = Path.Combine(here, "chats");
            Backup.Stage(real, here, true);
            string? said = Backup.ApplyPending(here);
            int Count(string dir, string name) => JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, name))).RootElement.GetArrayLength();
            foreach (var name in new[] { "playtime.json", "sessions.json", "speedtests.json" })
                if (File.Exists(Path.Combine(Settings.Dir, name))) Check("real " + name, Count(Settings.Dir, name) == Count(here, name), $"{Count(Settings.Dir, name)} -> {Count(here, name)}");
            using var was = JsonDocument.Parse(File.ReadAllText(Settings.FilePath));
            using var got = JsonDocument.Parse(File.ReadAllText(Path.Combine(here, "settings.json")));
            var gone = was.RootElement.EnumerateObject().Where(p => !got.RootElement.TryGetProperty(p.Name, out var v) || v.GetRawText().Length == 0 || System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(v.GetRawText()), System.Text.Json.Nodes.JsonNode.Parse(p.Value.GetRawText())) == false).Select(p => p.Name);
            log.Add($"     real settings left out: {string.Join(", ", gone)}");
            log.Add($"     {new FileInfo(real).Length / 1024} KB, {error ?? "readable"}, {said}");
        }
        catch (Exception ex) { log.Add("FAIL real " + ex.Message); }
        AiChats.TestRoot = oldRoot;
        File.WriteAllLines(Path.Combine(root, "log.txt"), log);
    }
}
