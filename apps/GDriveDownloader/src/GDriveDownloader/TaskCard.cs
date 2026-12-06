namespace GDriveDownloader;

/// <summary>
/// One row in the task list: a self-contained card showing a single queue item's
/// title, overall status, and independent video/audio progress bars, with its own
/// stop/remove button.
/// </summary>
internal sealed class TaskCard : Panel
{
    public QueueItem Item { get; }

    public event EventHandler? StopRequested;

    private readonly Label _titleLabel = new() { AutoSize = false, AutoEllipsis = true, Left = 14, Top = 12, Height = 20 };
    private readonly Label _statusBadge = new() { AutoSize = false, Width = 78, Height = 24, Top = 10 };
    private readonly Button _stopButton = new() { Width = 64, Height = 28, Top = 8 };

    private readonly Label _videoKindLabel = new() { Text = "視訊", AutoSize = true, Left = 14, Top = 46 };
    private readonly FlatProgressBar _videoBar = new() { Left = 56, Top = 51, Height = 8 };
    private readonly Label _videoStatusLabel = new() { AutoSize = false, AutoEllipsis = true, Left = 56, Top = 62, Height = 16 };

    private readonly Label _audioKindLabel = new() { Text = "音訊", AutoSize = true, Left = 14, Top = 84 };
    private readonly FlatProgressBar _audioBar = new() { Left = 56, Top = 89, Height = 8 };
    private readonly Label _audioStatusLabel = new() { AutoSize = false, AutoEllipsis = true, Left = 56, Top = 100, Height = 16 };

    public TaskCard(QueueItem item)
    {
        Item = item;

        Height = 126;
        Margin = new Padding(0, 0, 0, 10);
        BackColor = Theme.Surface;
        Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };

        Theme.StyleLabel(_titleLabel);
        _titleLabel.Font = Theme.SectionFont;
        _titleLabel.Text = item.Url;

        Theme.StylePill(_statusBadge, active: false);
        _statusBadge.Text = "等待中";

        Theme.StyleSecondaryButton(_stopButton);
        _stopButton.Text = "移除";
        _stopButton.Click += (_, _) => StopRequested?.Invoke(this, EventArgs.Empty);

        foreach (var label in new[] { _videoKindLabel, _audioKindLabel, _videoStatusLabel, _audioStatusLabel })
        {
            Theme.StyleCaption(label);
        }

        _videoStatusLabel.Text = "等待開始";
        _audioStatusLabel.Text = "等待開始";
        _videoBar.Fraction = 0;
        _audioBar.Fraction = 0;

        Controls.AddRange(new Control[]
        {
            _titleLabel, _statusBadge, _stopButton,
            _videoKindLabel, _videoBar, _videoStatusLabel,
            _audioKindLabel, _audioBar, _audioStatusLabel,
        });

        Resize += (_, _) => LayoutRight();
        LayoutRight();
    }

    public void SetWidth(int width)
    {
        Width = width;
    }

    public void SetTitle(string title)
    {
        _titleLabel.Text = title;
    }

    private void LayoutRight()
    {
        var right = ClientSize.Width - 14;
        _stopButton.Left = right - _stopButton.Width;
        _statusBadge.Left = _stopButton.Left - 8 - _statusBadge.Width;
        _titleLabel.Width = Math.Max(40, _statusBadge.Left - 12 - _titleLabel.Left);

        foreach (Control c in new Control[] { _videoBar, _videoStatusLabel, _audioBar, _audioStatusLabel })
        {
            c.Width = Math.Max(40, right - c.Left);
        }

        Invalidate();
    }

    public void SetStatus(QueueStatus status, string message)
    {
        var (text, active) = status switch
        {
            QueueStatus.Pending => ("等待中", false),
            QueueStatus.Downloading => ("下載中", true),
            QueueStatus.Completed => ("已完成", true),
            QueueStatus.Failed => ("失敗", false),
            QueueStatus.Cancelled => ("已取消", false),
            _ => (status.ToString(), false),
        };

        _statusBadge.Text = text;
        Theme.StylePill(_statusBadge, active);

        if (status == QueueStatus.Downloading)
        {
            Theme.StyleDangerButton(_stopButton);
            _stopButton.Text = "停止";
        }
        else
        {
            Theme.StyleSecondaryButton(_stopButton);
            _stopButton.Text = "移除";
        }

        if (status == QueueStatus.Completed)
        {
            _videoBar.Fraction = 1;
            _videoStatusLabel.Text = message;
            if (_audioStatusLabel.Text != "無音訊來源")
            {
                _audioBar.Fraction = 1;
                _audioStatusLabel.Text = "已合併";
            }
        }
        else if (status is QueueStatus.Failed or QueueStatus.Cancelled)
        {
            _videoBar.StopAnimation();
            _audioBar.StopAnimation();
            _videoStatusLabel.Text = message;
        }
    }

    public void SetVideoProgress(double? fraction, string label)
    {
        _videoBar.Fraction = fraction;
        _videoStatusLabel.Text = label;
    }

    public void SetAudioProgress(double? fraction, string label)
    {
        _audioBar.Fraction = fraction;
        _audioStatusLabel.Text = label;
    }

    public void SetAudioUnavailable()
    {
        _audioBar.Fraction = 0;
        _audioStatusLabel.Text = "無音訊來源";
    }
}
