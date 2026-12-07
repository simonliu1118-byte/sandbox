namespace GDriveDownloader;

/// <summary>
/// One 58px row in the task list: state icon, title and one status line on the
/// left; video/audio bars side by side (or a single merge bar) on the right;
/// icon buttons for the actions that apply to the current state.
/// </summary>
internal sealed class TaskRow : Panel
{
    public const int RowHeight = 58;

    private readonly StateIcon _icon = new() { Left = 14, Top = 16 };
    private readonly Label _title = new() { AutoSize = false, AutoEllipsis = true, Left = 52, Top = 10, Height = 20 };
    private readonly Label _sub = new() { AutoSize = false, AutoEllipsis = true, Left = 52, Top = 32, Height = 17 };

    private readonly FlatProgressBar _videoBar = new() { Top = 21 };
    private readonly Label _videoText = new() { AutoSize = false, AutoEllipsis = true, Top = 31, Height = 16 };
    private readonly FlatProgressBar _audioBar = new() { Top = 21 };
    private readonly Label _audioText = new() { AutoSize = false, AutoEllipsis = true, Top = 31, Height = 16 };
    private readonly FlatProgressBar _mergeBar = new() { Top = 21, BarColor = Theme.Merge };
    private readonly Label _mergeText = new() { AutoSize = false, Top = 31, Height = 16 };

    private readonly Button _actionButton = new() { Top = 15 };
    private readonly Button _removeButton = new() { Top = 15 };
    private readonly ToolTip _tips = new();
    private Action? _action;
    private bool _audioVisible = true;

    public TaskRow(QueueItem item)
    {
        Item = item;
        Height = RowHeight;
        BackColor = Theme.Surface;

        _title.Font = Theme.SectionFont;
        _title.ForeColor = Theme.TextPrimary;
        Theme.StyleCaption(_sub);
        foreach (var label in new[] { _videoText, _audioText, _mergeText })
        {
            Theme.StyleCaption(label);
        }

        _mergeText.TextAlign = ContentAlignment.TopLeft;
        Theme.StyleIconButton(_removeButton, Glyphs.Close);
        _removeButton.Click += (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty);
        _actionButton.Click += (_, _) => _action?.Invoke();

        _tips.SetToolTip(_removeButton, "移除");

        Controls.AddRange(new Control[] { _icon, _title, _sub, _videoBar, _videoText, _audioBar, _audioText, _mergeBar, _mergeText, _actionButton, _removeButton });
        Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        };
        Resize += (_, _) => DoLayout();
        Render();
    }

    public QueueItem Item { get; }

    public event EventHandler? StopRequested;

    public event EventHandler? RemoveRequested;

    public event EventHandler? RetryRequested;

    public event EventHandler? OpenFolderRequested;

    public void Render()
    {
        var item = Item;
        _title.Text = item.Title;
        _sub.ForeColor = Theme.TextSecondary;
        var showBars = false;
        var showMerge = false;

        switch (item.Status)
        {
            case QueueStatus.Pending:
                _icon.ShowWaiting();
                _sub.Text = "等待中";
                SetAction(null, null);
                break;

            case QueueStatus.Analyzing:
                _icon.ShowSpinner(Theme.Accent);
                _sub.Text = "分析畫質中…";
                SetAction(Glyphs.Stop, "停止", danger: true, () => StopRequested?.Invoke(this, EventArgs.Empty));
                break;

            case QueueStatus.Downloading:
                showBars = true;
                RenderDownloading(item);
                SetAction(Glyphs.Stop, "停止", danger: true, () => StopRequested?.Invoke(this, EventArgs.Empty));
                break;

            case QueueStatus.Merging:
                showMerge = true;
                _icon.ShowSpinner(Theme.Merge);
                _sub.Text = "合併視訊與音訊…";
                _mergeBar.Fraction = item.MergeFraction;
                _mergeText.Text = item.MergeFraction is double m ? $"合併中 {m * 100:0}%" : "合併中";
                SetAction(Glyphs.Stop, "停止", danger: true, () => StopRequested?.Invoke(this, EventArgs.Empty));
                break;

            case QueueStatus.Completed:
                _icon.ShowDone();
                _sub.Text = $"已完成 · {Format.Bytes(item.OutputBytes)} · 用時 {Format.Duration(item.Elapsed.Elapsed)}";
                SetAction(Glyphs.Folder, "在資料夾中顯示", danger: false, () => OpenFolderRequested?.Invoke(this, EventArgs.Empty));
                break;

            case QueueStatus.Failed:
                _icon.ShowError();
                _sub.ForeColor = Theme.Danger;
                _sub.Text = $"失敗：{item.ErrorMessage}";
                SetAction(Glyphs.Retry, "重試", danger: false, () => RetryRequested?.Invoke(this, EventArgs.Empty));
                break;

            case QueueStatus.Cancelled:
                _icon.ShowWaiting();
                _sub.Text = "已停止";
                SetAction(Glyphs.Retry, "重新下載", danger: false, () => RetryRequested?.Invoke(this, EventArgs.Empty));
                break;
        }

        _audioVisible = item.HasAudio;
        _videoBar.Visible = _videoText.Visible = showBars;
        _audioBar.Visible = _audioText.Visible = showBars && _audioVisible;
        _mergeBar.Visible = _mergeText.Visible = showMerge;
        _removeButton.Visible = !item.IsActive;
        DoLayout();
    }

    private void RenderDownloading(QueueItem item)
    {
        var video = item.Video;
        var audio = item.HasAudio ? item.Audio : default;
        var bytes = video.Bytes + audio.Bytes;
        long? total = video.Total is long vt && (!item.HasAudio || audio.Total is not null) ? vt + (audio.Total ?? 0) : null;

        if (total is > 0)
        {
            _icon.ShowPercent((double)bytes / total.Value);
        }
        else
        {
            _icon.ShowSpinner(Theme.Accent);
        }

        var parts = new List<string>();
        if (!string.IsNullOrEmpty(item.Quality))
        {
            parts.Add(item.Quality!);
        }

        parts.Add(total is > 0 ? $"{Format.Bytes(bytes)} / {Format.Bytes(total.Value)}" : Format.Bytes(bytes));
        var remaining = Remaining(video);
        if (item.HasAudio && Remaining(audio) is TimeSpan ra && (remaining is null || ra > remaining))
        {
            remaining = ra;
        }

        if (remaining is TimeSpan r)
        {
            parts.Add($"剩 {Format.Duration(r)}");
        }

        _sub.Text = string.Join(" · ", parts);

        _videoBar.Fraction = video.Fraction;
        _videoText.Text = StreamText("視訊", video);
        _audioBar.Fraction = audio.Fraction;
        _audioText.Text = StreamText("音訊", audio);
    }

    private static string StreamText(string kind, StreamProgress p)
    {
        if (p.Total is null && p.Bytes == 0)
        {
            return $"{kind} 連線中…";
        }

        if (p.Fraction is double f && f >= 1)
        {
            return $"{kind} 完成";
        }

        var percent = p.Fraction is double fr ? $"{fr * 100:0}%" : Format.Bytes(p.Bytes);
        return $"{kind} {percent} · {Format.Speed(p.BytesPerSecond)}";
    }

    private static TimeSpan? Remaining(StreamProgress p)
    {
        if (p.Total is not long total || p.BytesPerSecond < 1)
        {
            return null;
        }

        var left = total - p.Bytes;
        return left <= 0 ? null : TimeSpan.FromSeconds(left / p.BytesPerSecond);
    }

    private void SetAction(string? glyph, string? tip, bool danger = false, Action? action = null)
    {
        _action = action;
        _actionButton.Visible = glyph != null;
        if (glyph != null)
        {
            Theme.StyleIconButton(_actionButton, glyph, danger);
            _tips.SetToolTip(_actionButton, tip);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
        }

        base.Dispose(disposing);
    }

    private void DoLayout()
    {
        var right = ClientSize.Width - 12;
        _removeButton.Left = right - _removeButton.Width;
        var buttonsLeft = _removeButton.Visible ? _removeButton.Left : right + 4;
        _actionButton.Left = buttonsLeft - 4 - _actionButton.Width;
        var actionsLeft = right - 28 * 2 - 4;

        var progressWidth = Math.Clamp((int)(ClientSize.Width * 0.38), 220, 400);
        var progressLeft = actionsLeft - 20 - progressWidth;
        var anyProgress = _videoBar.Visible || _mergeBar.Visible;
        var infoRight = (anyProgress ? progressLeft : actionsLeft) - 16;
        _title.Width = Math.Max(60, infoRight - _title.Left);
        _sub.Width = Math.Max(60, infoRight - _sub.Left);

        var half = (progressWidth - 16) / 2;
        var videoWidth = _audioVisible ? half : progressWidth;
        _videoBar.SetBounds(progressLeft, _videoBar.Top, videoWidth, _videoBar.Height);
        _videoText.SetBounds(progressLeft, _videoText.Top, videoWidth, _videoText.Height);
        _audioBar.SetBounds(progressLeft + half + 16, _audioBar.Top, half, _audioBar.Height);
        _audioText.SetBounds(progressLeft + half + 16, _audioText.Top, half, _audioText.Height);
        _mergeBar.SetBounds(progressLeft, _mergeBar.Top, progressWidth, _mergeBar.Height);
        _mergeText.SetBounds(progressLeft, _mergeText.Top, progressWidth, _mergeText.Height);
        Invalidate();
    }
}
