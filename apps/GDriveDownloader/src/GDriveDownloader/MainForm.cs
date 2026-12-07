using System.Diagnostics;
using System.Reflection;

namespace GDriveDownloader;

internal sealed class MainForm : Form
{
    private const int Gutter = 20;
    private const int LogCollapsedHeight = 52;
    private const int LogExpandedHeight = 210;

    private readonly AppSettings _settings = AppSettings.Load();
    private readonly DownloadHistory _history = DownloadHistory.Load();
    private readonly List<QueueItem> _queue = new();
    private readonly System.Windows.Forms.Timer _weeklyTimer = new() { Interval = 30 * 60 * 1000 };
    private Task<string?>? _ffmpegTask;
    private bool _syncing;

    // ---- top bar ----
    private readonly Panel _topBar = new() { Dock = DockStyle.Top, Height = 68, BackColor = Theme.Surface };
    private readonly Label _titleLabel = new() { Text = "Google Drive 影片下載器", AutoSize = true, Left = 72, Top = 13 };
    private readonly Label _versionLabel = new() { AutoSize = true, Left = 73, Top = 40 };
    private readonly Button _loginButton = new() { Size = new Size(150, 34), Top = 17 };
    private readonly Button _settingsButton = new() { Text = "設定", Size = new Size(76, 34), Top = 17 };

    // ---- input ----
    private readonly Panel _inputPanel = new() { Dock = DockStyle.Top, Height = 86, BackColor = Theme.Surface };
    private readonly FieldBox _urlField = new() { Left = Gutter, Top = 14 };
    private readonly Button _addButton = new() { Text = "加入", Size = new Size(76, 36), Top = 14 };
    private readonly Label _hintLabel = new() { AutoSize = true, Left = Gutter, Top = 59 };

    // ---- list ----
    private readonly Panel _listHeader = new() { Dock = DockStyle.Top, Height = 52, BackColor = Theme.Window };
    private readonly Label _listTitle = new() { Text = "任務清單", AutoSize = true, Left = Gutter, Top = 19 };
    private readonly Label _countsLabel = new() { AutoSize = true, Top = 22 };
    private readonly Button _syncButton = new() { Text = "從來源頁面同步", Size = new Size(124, 30), Top = 14 };
    private readonly Button _clearButton = new() { Text = "清除已完成", Size = new Size(92, 30), Top = 14 };
    private readonly Panel _listHost = new() { Dock = DockStyle.Fill, BackColor = Theme.Window, Padding = new Padding(Gutter, 0, Gutter, 0) };
    private readonly Panel _listFrame = new() { Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = new Padding(1) };
    private readonly FlowLayoutPanel _rows = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Surface };
    private readonly Label _emptyLabel = new()
    {
        Text = "尚未加入影片。貼上 Google Drive 網址，或按「從來源頁面同步」。",
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
    };

    // ---- log ----
    private readonly Panel _logPanel = new() { Dock = DockStyle.Bottom, Height = LogCollapsedHeight, BackColor = Theme.Window, Padding = new Padding(Gutter, 12, Gutter, 0) };
    private readonly Panel _logFrame = new() { Dock = DockStyle.Fill, BackColor = Theme.Surface };
    private readonly Label _logTitle = new() { Text = "執行紀錄", AutoSize = true, Left = 12, Top = 10 };
    private readonly Label _lastLogLabel = new() { AutoSize = false, AutoEllipsis = true, Left = 80, Top = 11, Height = 18 };
    private readonly Button _openLogButton = new() { Text = "開啟 Log 資料夾", Size = new Size(112, 26), Top = 5 };
    private readonly Button _toggleLogButton = new() { Text = "展開 ▾", Size = new Size(64, 26), Top = 5 };
    private readonly TextBox _logBox = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, Left = 12, Top = 38, Visible = false };

    // ---- status bar ----
    private readonly Panel _statusBar = new() { Dock = DockStyle.Bottom, Height = 34, BackColor = Theme.Window };
    private readonly Label _statusLabel = new() { AutoSize = true, Left = Gutter, Top = 10 };
    private readonly Label _pathLabel = new() { AutoSize = true, Top = 10 };

    private readonly StreamWriter? _logFileWriter;
    private readonly string _logFilePath;

    public MainForm()
    {
        Directory.CreateDirectory(AppPaths.LogsDir);
        _logFilePath = Path.Combine(AppPaths.LogsDir, $"GDriveDownloader-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        try
        {
            _logFileWriter = new StreamWriter(_logFilePath, append: true) { AutoFlush = true };
        }
        catch
        {
            _logFileWriter = null;
        }

        Text = "GDriveDownloader - Google Drive 影片下載器";
        ClientSize = new Size(1000, 700);
        MinimumSize = new Size(820, 560);
        StartPosition = FormStartPosition.CenterScreen;
        Theme.ApplyForm(this);
        AppIcon.Apply(this);

        BuildLayout();
        WireEvents();
        UpdatePathLabels();
        UpdateCounts();

        Load += async (_, _) =>
        {
            Log($"Log 檔案：{_logFilePath}");
            await RefreshLoginStatusAsync();
            _weeklyTimer.Start();
            await SyncIfDueAsync();
        };
    }

    private void BuildLayout()
    {
        // top bar
        var headerIcon = AppIcon.CreateBitmap(48);
        Control iconControl = headerIcon != null
            ? new PictureBox { Image = headerIcon, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(40, 40), Location = new Point(Gutter, 14) }
            : new Panel { BackColor = Theme.Accent, Size = new Size(40, 40), Location = new Point(Gutter, 14) };
        Theme.StyleHeading(_titleLabel);
        Theme.StyleCaption(_versionLabel);
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        _versionLabel.Text = version is null ? string.Empty : $"版本 {version.Major}.{version.Minor}.{version.Build}";
        Theme.StyleSecondaryButton(_settingsButton);
        _loginButton.Text = "檢查登入狀態中…";
        Theme.StyleSecondaryButton(_loginButton);
        _topBar.Controls.AddRange(new Control[] { iconControl, _titleLabel, _versionLabel, _loginButton, _settingsButton, Theme.MakeDivider() });
        _topBar.Resize += (_, _) =>
        {
            _settingsButton.Left = _topBar.ClientSize.Width - Gutter - _settingsButton.Width;
            _loginButton.Left = _settingsButton.Left - 8 - _loginButton.Width;
        };

        // input
        _urlField.Placeholder = "貼上 Google Drive 影片網址，按 Enter 加入並自動開始下載";
        Theme.StylePrimaryButton(_addButton);
        Theme.StyleCaption(_hintLabel);
        _inputPanel.Controls.AddRange(new Control[] { _urlField, _addButton, _hintLabel, Theme.MakeDivider() });
        _inputPanel.Resize += (_, _) =>
        {
            _addButton.Left = _inputPanel.ClientSize.Width - Gutter - _addButton.Width;
            _urlField.Width = _addButton.Left - 8 - _urlField.Left;
        };

        // list header
        _listTitle.Font = Theme.HeaderFont;
        _listTitle.ForeColor = Theme.TextPrimary;
        Theme.StyleCaption(_countsLabel);
        Theme.StyleSecondaryButton(_syncButton);
        Theme.StyleGhostButton(_clearButton);
        _listHeader.Controls.AddRange(new Control[] { _listTitle, _countsLabel, _syncButton, _clearButton });
        _listHeader.Resize += (_, _) => LayoutListHeader();

        // list
        Theme.StyleCaption(_emptyLabel);
        _emptyLabel.Font = Theme.BodyFont;
        _emptyLabel.BackColor = Theme.Surface;
        _listFrame.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, _listFrame.Width - 1, _listFrame.Height - 1);
        };
        _listFrame.Controls.Add(_rows);
        _listFrame.Controls.Add(_emptyLabel);
        _emptyLabel.BringToFront();
        _rows.Visible = false; // only one of the empty hint and the rows is shown at a time
        _listHost.Controls.Add(_listFrame);
        _rows.Layout += (_, _) => SizeRows();

        // log
        _logTitle.Font = Theme.SectionFont;
        _logTitle.ForeColor = Theme.TextPrimary;
        Theme.StyleCaption(_lastLogLabel);
        Theme.StyleGhostButton(_openLogButton);
        Theme.StyleGhostButton(_toggleLogButton);
        _openLogButton.BackColor = _toggleLogButton.BackColor = Theme.Surface;
        _openLogButton.Font = _toggleLogButton.Font = Theme.CaptionFont;
        _logBox.Font = Theme.CaptionFont;
        _logBox.ForeColor = Theme.TextSecondary;
        _logBox.BackColor = Theme.Surface;
        _logFrame.Controls.AddRange(new Control[] { _logTitle, _lastLogLabel, _openLogButton, _toggleLogButton, _logBox });
        _logFrame.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, _logFrame.Width - 1, _logFrame.Height - 1);
        };
        _logFrame.Resize += (_, _) => LayoutLog();
        _logPanel.Controls.Add(_logFrame);

        // status bar
        Theme.StyleCaption(_statusLabel);
        Theme.StyleCaption(_pathLabel);
        _statusBar.Controls.AddRange(new Control[] { _statusLabel, _pathLabel, Theme.MakeDivider(DockStyle.Top) });
        _statusBar.Resize += (_, _) => _pathLabel.Left = _statusBar.ClientSize.Width - Gutter - _pathLabel.Width;

        // Dock order: the last control added docks first (outermost).
        Controls.Add(_listHost);
        Controls.Add(_logPanel);
        Controls.Add(_statusBar);
        Controls.Add(_listHeader);
        Controls.Add(_inputPanel);
        Controls.Add(_topBar);
    }

    private void LayoutListHeader()
    {
        _countsLabel.Left = _listTitle.Right + 10;
        _clearButton.Left = _listHeader.ClientSize.Width - Gutter - _clearButton.Width;
        _syncButton.Left = _clearButton.Left - 8 - _syncButton.Width;
    }

    private void LayoutLog()
    {
        var right = _logFrame.ClientSize.Width - 8;
        _toggleLogButton.Left = right - _toggleLogButton.Width;
        _openLogButton.Left = _toggleLogButton.Left - 4 - _openLogButton.Width;
        _lastLogLabel.Width = Math.Max(40, _openLogButton.Left - 12 - _lastLogLabel.Left);
        _logBox.SetBounds(12, 38, Math.Max(40, _logFrame.ClientSize.Width - 24), Math.Max(20, _logFrame.ClientSize.Height - 46));
    }

    private void SizeRows()
    {
        // Work out whether the vertical scrollbar is needed ourselves: ClientSize lags behind
        // while the panel is laying out, which left rows too wide and added a horizontal bar.
        var contentHeight = 0;
        foreach (Control row in _rows.Controls)
        {
            if (row.Visible)
            {
                contentHeight += row.Height + row.Margin.Vertical;
            }
        }

        var width = _rows.Width - (contentHeight > _rows.Height ? SystemInformation.VerticalScrollBarWidth : 0);
        foreach (Control row in _rows.Controls)
        {
            if (row.Width != width)
            {
                row.Width = width;
            }
        }
    }

    private void WireEvents()
    {
        _addButton.Click += (_, _) => AddFromInput();
        _urlField.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                AddFromInput();
            }
        };
        _loginButton.Click += async (_, _) => await OpenLoginAsync();
        _settingsButton.Click += (_, _) => OpenSettings();
        _syncButton.Click += async (_, _) => await SyncAsync(automatic: false);
        _clearButton.Click += (_, _) => ClearCompleted();
        _openLogButton.Click += (_, _) => OpenFolder(AppPaths.LogsDir);
        _toggleLogButton.Click += (_, _) => ToggleLog();
        _weeklyTimer.Tick += async (_, _) => await SyncIfDueAsync();
        FormClosing += OnFormClosing;
        FormClosed += (_, _) =>
        {
            _weeklyTimer.Dispose();
            _logFileWriter?.Dispose();
        };
    }

    // ---------------- queue ----------------

    private void AddFromInput()
    {
        var url = _urlField.Box.Text.Trim();
        if (url.Length == 0)
        {
            return;
        }

        var fileId = DriveLink.TryGetFileId(url);
        if (fileId is null || !url.Contains("drive.google.com", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "請貼上有效的 Google Drive 影片網址。", "網址格式錯誤", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!Enqueue(url, fileId, title: null))
        {
            Log("這部影片已經在清單中。");
        }

        _urlField.Box.Clear();
    }

    /// <summary>Adds a task and starts it right away if a download slot is free.</summary>
    private bool Enqueue(string url, string? fileId, string? title)
    {
        if (fileId != null && _queue.Any(q => q.FileId == fileId && q.Status != QueueStatus.Completed))
        {
            return false;
        }

        var item = new QueueItem(url, fileId, title);
        var row = new TaskRow(item) { Width = _rows.ClientSize.Width, Margin = Padding.Empty };
        row.StopRequested += (_, _) => item.Cts?.Cancel();
        row.RemoveRequested += (_, _) => RemoveItem(item);
        row.RetryRequested += (_, _) =>
        {
            item.ResetForRun();
            item.Row?.Render();
            StartNext();
        };
        row.OpenFolderRequested += (_, _) => RevealFile(item.OutputPath);
        item.Row = row;
        _queue.Add(item);
        _rows.Controls.Add(row);
        _emptyLabel.Visible = false;
        _rows.Visible = true;
        UpdateCounts();
        StartNext();
        return true;
    }

    private void StartNext()
    {
        while (_queue.Count(q => q.IsActive) < _settings.MaxConcurrentDownloads)
        {
            var next = _queue.FirstOrDefault(q => q.Status == QueueStatus.Pending);
            if (next is null)
            {
                break;
            }

            _ = RunItemAsync(next);
        }

        UpdateCounts();
    }

    private async Task RunItemAsync(QueueItem item)
    {
        // Mark active before the first await so StartNext counts this slot as taken.
        item.Status = QueueStatus.Analyzing;
        item.Elapsed.Restart();
        using var cts = new CancellationTokenSource();
        item.Cts = cts;
        item.Row?.Render();

        DownloadEngineResult result;
        try
        {
            _ffmpegTask ??= ToolManager.EnsureFfmpegAsync(Log);
            var ffmpeg = await _ffmpegTask;
            Directory.CreateDirectory(_settings.DownloadDirectory);
            var callbacks = new DownloadCallbacks
            {
                Log = message => Log($"[{item.Title}] {message}"),
                Title = title => Update(item, () => item.Title = title),
                Quality = quality => item.Quality = quality,
                Phase = phase => Update(item, () => item.Status = phase switch
                {
                    DownloadPhase.Analyzing => QueueStatus.Analyzing,
                    DownloadPhase.Downloading => QueueStatus.Downloading,
                    _ => QueueStatus.Merging,
                }),
                VideoProgress = p => Update(item, () => item.Video = p),
                AudioProgress = p => Update(item, () => item.Audio = p),
                AudioAvailable = has => Update(item, () => item.HasAudio = has),
                MergeProgress = f => Update(item, () => item.MergeFraction = f),
            };
            result = await DownloadEngine.RunAsync(item.Url, _settings.DownloadDirectory, ffmpeg, callbacks, cts.Token);
        }
        catch (OperationCanceledException)
        {
            result = DownloadEngineResult.Failed("已取消");
        }
        catch (Exception ex)
        {
            result = DownloadEngineResult.Failed(ex.Message);
        }

        item.Elapsed.Stop();
        var cancelled = cts.IsCancellationRequested;
        item.Cts = null;

        if (item.RemoveWhenStopped)
        {
            item.Status = QueueStatus.Cancelled;
            RemoveItem(item);
        }
        else if (result.Success && !cancelled)
        {
            item.Status = QueueStatus.Completed;
            item.OutputPath = result.OutputPath;
            item.OutputBytes = result.OutputPath != null && File.Exists(result.OutputPath) ? new FileInfo(result.OutputPath).Length : 0;
            if (item.FileId != null && result.OutputPath != null)
            {
                _history.Record(item.FileId, result.Title ?? item.Title, result.OutputPath);
            }

            Log($"[{item.Title}] 下載完成：{result.OutputPath}");
        }
        else if (cancelled)
        {
            item.Status = QueueStatus.Cancelled;
            Log($"[{item.Title}] 已停止。");
        }
        else
        {
            item.Status = QueueStatus.Failed;
            item.ErrorMessage = result.ErrorMessage ?? "未知錯誤";
            Log($"[{item.Title}] 下載失敗：{item.ErrorMessage}");
        }

        item.Row?.Render();
        StartNext();
    }

    private void Update(QueueItem item, Action change)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => Update(item, change));
            return;
        }

        change();
        item.Row?.Render();
        UpdateCounts();
    }

    private void RemoveItem(QueueItem item)
    {
        if (item.IsActive)
        {
            item.RemoveWhenStopped = true;
            item.Cts?.Cancel();
            return;
        }

        _queue.Remove(item);
        if (item.Row != null)
        {
            _rows.Controls.Remove(item.Row);
            item.Row.Dispose();
            item.Row = null;
        }

        _emptyLabel.Visible = _queue.Count == 0;
        _rows.Visible = _queue.Count > 0;
        UpdateCounts();
    }

    private void ClearCompleted()
    {
        foreach (var item in _queue.Where(q => q.Status == QueueStatus.Completed).ToList())
        {
            RemoveItem(item);
        }
    }

    private void UpdateCounts()
    {
        var active = _queue.Count(q => q.IsActive);
        var pending = _queue.Count(q => q.Status == QueueStatus.Pending);
        var done = _queue.Count(q => q.Status == QueueStatus.Completed);
        var failed = _queue.Count(q => q.Status == QueueStatus.Failed);
        _countsLabel.Text = $"下載中 {active} · 等待 {pending} · 已完成 {done}";
        _statusLabel.Text = $"下載中 {active} 筆 · 等待 {pending} 筆 · 已完成 {done} 筆 · 失敗 {failed} 筆　（同時最多 {_settings.MaxConcurrentDownloads} 筆）";
        LayoutListHeader();
    }

    // ---------------- source page sync ----------------

    private async Task SyncIfDueAsync()
    {
        if (!_syncing && _settings.IsDueForWeeklySync(DateTime.UtcNow))
        {
            Log("距離上次讀取來源頁面已超過一週，自動檢查新影片…");
            await SyncAsync(automatic: true);
        }
    }

    private async Task SyncAsync(bool automatic)
    {
        if (_syncing)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_settings.SourcePageUrl))
        {
            if (!automatic)
            {
                MessageBox.Show(this, "請先在「設定」裡填入來源頁面網址。", "從來源頁面同步", MessageBoxButtons.OK, MessageBoxIcon.Information);
                OpenSettings();
            }

            return;
        }

        _syncing = true;
        _syncButton.Enabled = false;
        _syncButton.Text = "同步中…";
        try
        {
            var videos = await SourcePage.ReadAsync(_settings.SourcePageUrl, CancellationToken.None);
            var plan = SourcePage.Plan(videos, _settings, _history);
            var added = plan.Where(p => p.ShouldDownload).Count(p => Enqueue(DriveLink.ViewUrl(p.Video.FileId), p.Video.FileId, p.Video.Title));
            _settings.LastSyncUtc = DateTime.UtcNow;
            _settings.Save();
            Log($"來源頁面讀取完成：共 {videos.Count} 部，新加入 {added} 部，略過 {plan.Count(p => !p.ShouldDownload)} 部。");
        }
        catch (Exception ex)
        {
            Log($"來源頁面讀取失敗：{ex.Message}");
        }
        finally
        {
            _syncing = false;
            _syncButton.Enabled = true;
            _syncButton.Text = "從來源頁面同步";
        }
    }

    // ---------------- settings, login, misc ----------------

    private void OpenSettings()
    {
        using var form = new SettingsForm(_settings, _history);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            UpdatePathLabels();
            UpdateCounts();
            StartNext();
        }
    }

    private void UpdatePathLabels()
    {
        _hintLabel.Text = $"儲存位置：{_settings.DownloadDirectory}　·　公開影片不需登入，私人影片請先登入 Google";
        _pathLabel.Text = $"儲存位置：{_settings.DownloadDirectory}";
        _pathLabel.Left = _statusBar.ClientSize.Width - Gutter - _pathLabel.PreferredWidth;
    }

    private async Task RefreshLoginStatusAsync()
    {
        _loginButton.Enabled = false;
        _loginButton.Text = "檢查登入狀態中…";
        var loggedIn = await LoginStatusChecker.IsLoggedInAsync();
        _loginButton.Enabled = true;
        if (loggedIn)
        {
            _loginButton.Text = "✓ 已登入 Google";
            Theme.StyleSuccessButton(_loginButton);
        }
        else
        {
            _loginButton.Text = "登入 Google 帳號";
            Theme.StylePrimaryButton(_loginButton);
        }
    }

    private async Task OpenLoginAsync()
    {
        using var loginForm = new GoogleLoginForm();
        loginForm.ShowDialog(this);
        await RefreshLoginStatusAsync();
    }

    private void ToggleLog()
    {
        var expand = !_logBox.Visible;
        _logBox.Visible = expand;
        _logPanel.Height = expand ? LogExpandedHeight : LogCollapsedHeight;
        _toggleLogButton.Text = expand ? "收合 ▴" : "展開 ▾";
        if (expand)
        {
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.ScrollToCaret();
        }
    }

    private void Log(string message)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => Log(message));
            return;
        }

        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        _logBox.AppendText(line + Environment.NewLine);
        _lastLogLabel.Text = line;
        try
        {
            _logFileWriter?.WriteLine(line);
        }
        catch
        {
            // The on-screen log remains available.
        }
    }

    private void RevealFile(string? path)
    {
        if (path != null && File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        else
        {
            OpenFolder(_settings.DownloadDirectory);
        }
    }

    private void OpenFolder(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch
        {
            MessageBox.Show(this, folder, "開啟資料夾失敗", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        var active = _queue.Count(q => q.IsActive);
        if (active == 0)
        {
            return;
        }

        var answer = MessageBox.Show(this, $"還有 {active} 部影片正在下載，確定要結束嗎？未完成的下載會被中止。", "結束程式", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        foreach (var item in _queue.Where(q => q.IsActive))
        {
            item.Cts?.Cancel();
        }
    }
}
