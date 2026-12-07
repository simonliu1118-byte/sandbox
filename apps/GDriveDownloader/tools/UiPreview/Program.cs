using System.Drawing.Imaging;
using System.Reflection;

namespace GDriveDownloader.UiPreview;

/// <summary>
/// Renders the real forms to PNG on a Windows CI runner: the main window with a
/// task row in every state, and the settings dialog. Rows are injected without
/// starting downloads, so nothing touches the network.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var outDir = args.Length > 0 ? args[0] : "ui-preview";
        Directory.CreateDirectory(outDir);

        // Load handlers (e.g. the login check) may still finish after a preview window
        // has been closed; that is expected here and must not abort the run.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Console.WriteLine($"ignored: {e.Exception.Message}");
        ApplicationConfiguration.Initialize();

        using (var main = new MainForm { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) })
        {
            main.Show();
            Pump();
            Save(main, Path.Combine(outDir, "1-main-empty.png"));

            var rows = (FlowLayoutPanel)Field(main, "_rows");
            ((Control)Field(main, "_emptyLabel")).Visible = false;
            ((Control)Field(main, "_rows")).Visible = true;
            foreach (var item in SampleItems())
            {
                var row = new TaskRow(item) { Width = rows.ClientSize.Width, Margin = Padding.Empty };
                item.Row = row;
                rows.Controls.Add(row);
            }

            Pump();
            Save(main, Path.Combine(outDir, "2-main-tasks.png"));

            main.ClientSize = new Size(820, main.ClientSize.Height);
            Pump();
            Save(main, Path.Combine(outDir, "3-main-narrow.png"));
            main.Close();
        }

        var settings = new AppSettings { IgnoreKeywords = { "催眠", "學長練股" }, LastSyncUtc = DateTime.UtcNow.AddDays(-2) };
        using (var dialog = new SettingsForm(settings, DownloadHistory.Load(Path.Combine(outDir, "history.json"))) { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) })
        {
            dialog.Show();
            var videos = new List<SourceVideo>
            {
                new("v01", "歷史與人性-20261203"), new("v02", "2026精兵虎豹騎-20261201"), new("v03", "2026精兵虎豹騎-20261124"),
                new("v04", "每月加碼提升-20261119"), new("v05", "2026精兵虎豹騎-20261117"), new("v06", "催眠-15分專注目標放鬆版"),
                new("v07", "學長練股程式操作教學"), new("v08", "每月加碼提升-20260618"), new("v09", "2026精兵虎豹騎-20260616"),
                new("v10", "歷史與人性-20261105"), new("v11", "2026精兵虎豹騎-20261103"),
            };
            Field(dialog, "_excluded").GetType().GetMethod("Add")!.Invoke(Field(dialog, "_excluded"), new object[] { "v08" });
            dialog.GetType().GetField("_videos", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(dialog, videos);
            dialog.GetType().GetMethod("PopulateList", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dialog, null);
            Pump();
            Save(dialog, Path.Combine(outDir, "4-settings.png"));
            dialog.Close();
        }

        using (var countdown = new UpdateCountdownForm("GDriveDownloader", "1.0.1", 10, () => false) { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) })
        {
            countdown.Show();
            Application.DoEvents();
            Save(countdown, Path.Combine(outDir, "5-update-countdown.png"));
            countdown.Close();
        }

        // The self-update script, filled in with sample paths, for the CI PowerShell syntax check.
        File.WriteAllText(Path.Combine(outDir, "apply-update.ps1"),
            AppUpdater.BuildScript(1234, @"C:\Temp\update-V1.0.1\unpacked\GDriveDownloader", @"C:\Apps\GDriveDownloader",
                @"C:\Apps\GDriveDownloader\GDriveDownloader.exe", @"C:\Temp\update-V1.0.1", new Version(1, 0, 1), restart: true),
            new System.Text.UTF8Encoding(true));

        return 0;
    }

    private static IEnumerable<QueueItem> SampleItems()
    {
        const long Mb = 1024 * 1024;
        yield return new QueueItem("u", "a", "2026精兵虎豹騎-20261201") { Status = QueueStatus.Analyzing };
        yield return new QueueItem("u", "b", "2026精兵虎豹騎-20261124")
        {
            Status = QueueStatus.Downloading,
            Quality = "1080p",
            Video = new StreamProgress(228 * Mb, 393 * Mb, 4.8 * Mb),
            Audio = new StreamProgress(114 * Mb, 114 * Mb, 0),
        };
        yield return new QueueItem("u", "c", "每月加碼提升-20261119（無音訊來源範例）")
        {
            Status = QueueStatus.Downloading,
            Quality = "720p",
            HasAudio = false,
            Video = new StreamProgress(40 * Mb, 228 * Mb, 2.5 * Mb),
        };
        yield return new QueueItem("u", "d", "2026精兵虎豹騎-20261117") { Status = QueueStatus.Merging, MergeFraction = 0.45 };
        yield return new QueueItem("u", "e", "歷史與人性-20261105") { Status = QueueStatus.Pending };
        yield return new QueueItem("u", "f", "2026精兵虎豹騎-20260616") { Status = QueueStatus.Completed, OutputBytes = 532_600_000 };
        yield return new QueueItem("u", "g", "歷史與人性-20261203") { Status = QueueStatus.Failed, ErrorMessage = "沒有偵測到任何 videoplayback 來源，可能尚未登入、沒有權限，或影片無法播放。" };
        yield return new QueueItem("u", "h", "2026精兵虎豹騎-20261110") { Status = QueueStatus.Cancelled };
    }

    private static object Field(object target, string name) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    private static void Pump()
    {
        for (var i = 0; i < 20; i++)
        {
            Application.DoEvents();
            Thread.Sleep(25);
        }
    }

    private static void Save(Form form, string path)
    {
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
        bitmap.Save(path, ImageFormat.Png);
        Console.WriteLine($"saved {path} ({form.Width}x{form.Height})");
    }
}
