using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace GameHUD;

/// <summary>General → one file with all of GameHUD's settings and history, and back from it.</summary>
public partial class ControlPanel
{
    static string? _backupSaid; // stays when the panel reopens; at first, what came of a restore

    void BuildBackup()
    {
        BackupBody.Children.Clear();
        BackupBody.Children.Add(H2(Tr("نسخة احتياطية من البرنامج")));
        BackupBody.Children.Add(Dim(Tr("ملف واحد فيه إعداداتك وثيماتك وبروفايلات الكرت وساعات اللعب ومحادثات المساعد مع صورها. إذا فرمتت الجهاز بترجّعه وبيرجع كل شي. مفتاح جيميناي ورابط الموبايل ما بينحطوا بالملف.")));

        var said = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Text = _backupSaid ?? _host.RestoreNote ?? "" };
        void Say(string text) { _backupSaid = said.Text = text; said.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible; }
        Say(said.Text);

        var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        Button Add(string text, string style, Func<Task> click)
        {
            var b = new Button { Style = (Style)FindResource(style), Content = text, Margin = new Thickness(0, 0, 8, 0) };
            b.Click += async (_, _) =>
            {
                row.IsEnabled = false;
                try { await click(); }
                catch (Exception ex) { Say(Tr("ما زبط: ") + ex.Message); }
                finally { row.IsEnabled = true; }
            };
            row.Children.Add(b);
            return b;
        }

        Add(Tr("احفظ نسخة"), "Primary", async () =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Tr("وين أحفظ النسخة؟"), FileName = $"GameHUD {DateTime.Now:yyyy-MM-dd}", DefaultExt = Backup.Extension, Filter = Tf($"نسخة GameHUD (*{Backup.Extension})|*{Backup.Extension}"),
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dlg.ShowDialog(this) != true) return;
            Say(Tr("عم احفظ…"));
            await _host.BackupTo(dlg.FileName);
            string where = Path.GetPathRoot(dlg.FileName) ?? "", windows = Path.GetPathRoot(Environment.SystemDirectory) ?? "";
            Say(Tf($"✓ انحفظت ({new FileInfo(dlg.FileName).Length / 1048576.0:0.0} MB): {dlg.FileName}")
                + (where.Equals(windows, StringComparison.OrdinalIgnoreCase) ? Tr("\nهي على نفس قرص ويندوز: انسخها على فلاشة أو قرص تاني قبل ما تفرمت.") : ""));
        });

        Add(Tr("رجّع من ملف"), "Btn", async () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = Tr("اختار النسخة"), Filter = Tf($"نسخة GameHUD (*{Backup.Extension})|*{Backup.Extension}") };
            if (dlg.ShowDialog(this) == true) await Restore(dlg.FileName, true);
        });

        if (File.Exists(Backup.Before(Settings.Dir)))
            Add(Tr("رجّع إعداداتي اللي قبل الترجيع"), "Btn", () => Restore(Backup.Before(Settings.Dir), false));

        BackupBody.Children.Add(row);
        BackupBody.Children.Add(said);

        async Task Restore(string file, bool describe)
        {
            Say(Tr("عم افحص الملف…"));
            var (info, error) = await Task.Run(() => Backup.Check(file));
            if (info == null) { Say(error ?? Tr("ما زبط.")); return; }
            string what = describe ? Tf($"نسخة يوم {info.When:yyyy-MM-dd} الساعة {info.When:HH:mm}: الإعدادات، {info.Themes} ثيم، {info.Chats} محادثة، و{info.Plays} مرة لعب.") : Tr("إعداداتك متل ما كانت قبل آخر ترجيع.");
            if (MessageBox.Show(this, what + Tr("\n\nإعداداتك الحالية بتتبدّل فيها، وبتضل محفوظة إذا بدك ترجعلها. المحادثات وساعات اللعب الموجودة هلق بتضل كلها.\nالبرنامج بيسكّر وبيفتح لحاله. كمّل؟"),
                "GameHUD", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { Say(""); return; }
            _host.RestoreFrom(file, !describe || _host.SameHardware(info));
        }
    }
}
