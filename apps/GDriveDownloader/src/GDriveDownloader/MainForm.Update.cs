namespace GDriveDownloader;

/// <summary>
/// Updating itself from GitHub Releases, the same way as CYERPAutoInput: checked 20 seconds after
/// start and every four hours; a downloaded update is put in place and the program restarted only
/// while nothing is downloading or queued and no other window is open, otherwise when the program
/// is closed. It shows a banner while it downloads and waits, a 10-second countdown (「稍後再更新」
/// waits 30 minutes), the script's 「正在更新」 window, and after the restart 「已更新」 or
/// 「更新失敗」 with the old version running and another try in 8 hours.
/// </summary>
internal sealed partial class MainForm
{
    private const string ProgramName = "GDriveDownloader";
    private const int UpdateCountdownSeconds = 10;
    private static readonly TimeSpan UpdateLater = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan UpdateRetryAfterFailure = TimeSpan.FromHours(8);

    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 30_000 };
    private readonly UpdateBanner _updateBanner = new();
    private DateTime _nextUpdateCheck = DateTime.Now.AddSeconds(20);
    private DateTime _updateNotBefore = DateTime.MinValue;
    private (string Folder, Version Version)? _updateReady;
    private bool _updating;
    private bool _updateApplied;

    /// <summary>Only the real program updates itself (not the CI preview tool).</summary>
    private static bool UpdatesEnabled =>
        string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), ProgramName, StringComparison.OrdinalIgnoreCase);

    private void AddUpdateBanner()
    {
        Controls.Add(_updateBanner);
        // Dock directly under the top bar.
        Controls.SetChildIndex(_updateBanner, Controls.GetChildIndex(_topBar));
    }

    private void StartUpdateChecks()
    {
        if (!UpdatesEnabled)
        {
            return;
        }

        var updater = new AppUpdater(Log);
        AppUpdater.CleanLeftovers();
        ShowUpdateOutcome(updater.TakeOutcome());
        _updateTimer.Tick += async (_, _) => await UpdateTickAsync(updater);
        _updateTimer.Start();
        FormClosed += (_, _) =>
        {
            _updateTimer.Stop();
            if (_updateReady is { } ready && !_updateApplied)
            {
                TryApply(updater, ready, restart: false);
            }
        };
    }

    private void ShowUpdateOutcome(UpdateOutcome? outcome)
    {
        if (outcome is null)
        {
            return;
        }

        if (outcome.Ok && outcome.Version == AppVersionInfo.Version)
        {
            Log($"自動更新：已更新到 V{outcome.Version}。");
            _updateBanner.Show(UpdateBannerKind.Success, $"已更新到 V{outcome.Version}。", TimeSpan.FromSeconds(10));
            return;
        }

        Log($"自動更新：更新到 V{outcome.Version} 失敗：{outcome.Detail}");
        _nextUpdateCheck = DateTime.Now + UpdateRetryAfterFailure;
        _updateBanner.Show(UpdateBannerKind.Failure,
            $"更新到 V{outcome.Version} 失敗，目前仍是 V{AppVersionInfo.Version}；8 小時後會再試，也可以到 {UpdateOutcome.ReleasesPage} 下載 zip 解壓覆蓋。");
    }

    private bool IdleForUpdate(int windows = 1) =>
        _queue.All(q => !q.IsActive && q.Status != QueueStatus.Pending) &&
        !_syncing &&
        Application.OpenForms.Cast<Form>().Count(f => f.Visible) == windows;

    private async Task UpdateTickAsync(AppUpdater updater)
    {
        if (_updating || _updateApplied)
        {
            return;
        }

        if (_updateReady is null)
        {
            if (DateTime.Now < _nextUpdateCheck)
            {
                return;
            }

            _nextUpdateCheck = DateTime.Now.AddHours(4);
            _updating = true;
            try
            {
                if (await updater.PrepareAsync(CancellationToken.None, offer =>
                        BeginInvoke(() => _updateBanner.Show(UpdateBannerKind.Progress, $"發現新版 V{offer.Version.ToString(3)}，下載中…"))) is { } ready)
                {
                    _updateReady = (ready.Folder, ready.Offer.Version);
                    _updateBanner.Show(UpdateBannerKind.Progress, $"新版 V{ready.Offer.Version.ToString(3)} 已下載，沒有下載工作時會自動更新。");
                }
            }
            catch (Exception ex)
            {
                // An update must never stop the program; the next check tries again.
                Log($"自動更新：檢查失敗（{ex.GetType().Name}: {ex.Message}）。");
                _updateBanner.HideBanner();
            }
            finally
            {
                _updating = false;
            }
        }

        if (_updateReady is not { } update || DateTime.Now < _updateNotBefore || !IdleForUpdate())
        {
            return;
        }

        _updating = true;
        DialogResult answer;
        using (var countdown = new UpdateCountdownForm(ProgramName, update.Version.ToString(3), UpdateCountdownSeconds, () => !IdleForUpdate(windows: 2)))
        {
            answer = countdown.ShowDialog(this);
        }

        if (answer == DialogResult.Ignore)
        {
            _updateNotBefore = DateTime.Now + UpdateLater;
            _updateBanner.Show(UpdateBannerKind.Progress, $"新版 V{update.Version.ToString(3)} 已延後，{_updateNotBefore:HH:mm} 後沒有下載工作時會自動更新。");
        }

        if (answer == DialogResult.OK && IdleForUpdate() && TryApply(updater, update, restart: true))
        {
            Log("自動更新：程式即將關閉並更新，完成後會自動重新開啟。");
            Close();
            return;
        }

        _updating = false;
    }

    private bool TryApply(AppUpdater updater, (string Folder, Version Version) update, bool restart)
    {
        try
        {
            updater.ApplyAfterExit(update.Folder, update.Version, restart);
            _updateApplied = true;
            return true;
        }
        catch (Exception ex)
        {
            Log($"自動更新：無法套用（{ex.GetType().Name}: {ex.Message}）。");
            _updateReady = null;
            _updateBanner.HideBanner();
            return false;
        }
    }
}
