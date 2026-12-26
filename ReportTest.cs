using System.IO;

namespace GameHUD;

public partial class App
{
    /// <summary>--reporttest &lt;folder&gt;: what a report has in it, and what the search finds, with pictures. Nothing is sent, opened or saved.</summary>
    async Task ReportTest(string dir)
    {
        Directory.CreateDirectory(dir);
        using var o = new StreamWriter(Path.Combine(dir, "log.txt")) { AutoFlush = true };
        int bad = 0;
        void Is(string what, bool good, object? got = null) { if (!good) bad++; o.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(got == null ? "" : "  → " + got)}"); }
        try
        {
            // a log as the program writes it, with everything in it that mustn't get out
            string log = Path.Combine(dir, "error.log");
            File.WriteAllText(log, "[2026-12-20 10:00:00Z] System.Exception: an old one\n\n[2026-12-26 03:11:00Z] System.InvalidOperationException: Could not open C:\\Users\\John Smith\\Documents\\secret-place\\save.dat for someone@mail.example, PC johns-pc, user jsmith2\r\n ---> System.Net.Http.HttpRequestException: 192.168.1.20:8080 and [fe80::1c2:aa:bb:cc] refused https://api.example.com/v1/x?latitude=32.6&key=AIza" + "SyA1234567890abcdefghijklmnopqrstuv\n   at GameHUD.FanGuard.Set(Int32 pct) in D:\\work\\me\\FanGuard.cs:line 88\n   at System.Net.Http.HttpConnectionPool.HandleNonSuccessAndDebuggerNotification(Task task)\n   Version=8.0.0.0\n\n");
            string last = Report.Clean(Report.LastError(log), "jsmith2", "johns-pc");
            o.WriteLine("---\n" + last + "\n---");
            Is("only the last one", !last.Contains("an old one") && last.StartsWith("[2026-12-26 03:11:00Z]"));
            Is("nothing private", !new[] { "John", "Users", "Documents", "secret-place", "someone", "johns-pc", "jsmith2", "192.168", "fe80", "latitude", "AIza", "work" }.Any(last.Contains));
            Is("what helps stays", new[] { "InvalidOperationException", "save.dat", "FanGuard.Set(Int32 pct)", "FanGuard.cs:line 88", "HandleNonSuccessAndDebuggerNotification", "Version=8.0.0.0", "api.example.com" }.All(last.Contains));
            Is("no log, no error", Report.LastError(Path.Combine(dir, "none.log")) == "");
            File.WriteAllText(Path.Combine(dir, "guard.log"), "2026-12-26 03:11:00 fan guard: IOException The handle is invalid\n2026-12-26 03:12:00 fan guard: IOException again\n");
            Is("the fan guard's lines too", Report.LastError(Path.Combine(dir, "guard.log")).EndsWith("again"));

            var panel = new ControlPanel(this) { Left = -4000, Top = 40, ShowActivated = false, ReportLog = log };
            panel.Show();
            panel.ShowPage("general");
            await Task.Delay(1200);
            await panel.ReportWalk(Is, (e, name) => SaveElementPng(e, Path.Combine(dir, name + ".png")));

            // the same page however it's written
            var pairs = Lang.Rtl
                ? new[] { ("الاضاءة", "الإضاءه"), ("الاعدادات", "الإعدادات"), ("بطاريات", "بطاريّات"), ("مدينه", "مدينة"), ("اوفركلوك", "أوفركلوك"), ("نسخه احتياطيه", "نسخة احتياطية"), ("مشكله", "مشكلة"), ("شبكه", "شبكة"), ("تجربه", "تجربة") }
                : new[] { ("FAN", "fan"), ("Backup", "backup") };
            foreach (var (a, b) in pairs)
            {
                var x = panel.SearchFor(a); var y = panel.SearchFor(b);
                Is($"search: {a} = {b}", x.Length > 0 && x[0] == y.FirstOrDefault(), string.Join(" | ", x));
            }
            Is("search: nothing for nonsense", panel.SearchFor("qqzzx").Length == 0);
            panel.Close();
        }
        catch (Exception ex) { bad++; o.WriteLine("FAIL " + ex); }
        o.WriteLine(bad == 0 ? "all good" : bad + " bad");
        ExitApp();
    }
}
