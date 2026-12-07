namespace GDriveDownloader;

/// <summary>
/// Download folder, source page, ignore keywords, per-video "不要下載" ticks,
/// concurrency and weekly auto-sync. Edits a working copy; only "儲存" applies.
/// </summary>
internal sealed class SettingsForm : Form
{
    private const int Pad = 22;
    private const int ContentWidth = 716;

    private readonly AppSettings _settings;
    private readonly DownloadHistory _history;
    private readonly HashSet<string> _excluded;
    private readonly List<string> _keywords;
    private List<SourceVideo> _videos = new();
    private bool _populating;

    private readonly FieldBox _folderField = new();
    private readonly Button _folderButton = new() { Text = "變更…", Size = new Size(84, 36) };
    private readonly FieldBox _urlField = new();
    private readonly Button _readButton = new() { Text = "讀取清單", Size = new Size(96, 36) };
    private const int FooterHeight = 58;
    private int _contentBottom;
    private readonly Label _urlStatus = new() { AutoSize = false, Height = 18 };
    private readonly FlowLayoutPanel _tags = new() { Height = 30, WrapContents = false, AutoScroll = false };
    private readonly FieldBox _keywordField = new(30) { Width = 150 };
    private readonly Button _addKeywordButton = new() { Text = "新增", Size = new Size(56, 30) };
    private readonly Label _listTitle = new() { AutoSize = true };
    private readonly CheckBox _skipDownloaded = new() { Text = "略過已下載過的影片", AutoSize = true };
    private readonly ListView _list = new()
    {
        View = View.Details,
        CheckBoxes = true,
        FullRowSelect = true,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
        BorderStyle = BorderStyle.FixedSingle,
    };

    private readonly NumericUpDown _concurrent = new() { Minimum = AppSettings.MinConcurrent, Maximum = AppSettings.MaxConcurrent, Width = 56 };
    private readonly CheckBox _weekly = new() { Text = "每週自動讀取來源頁面，下載新影片", AutoSize = true };
    private readonly Label _lastSync = new() { AutoSize = true };
    private readonly Button _saveButton = new() { Text = "儲存", Size = new Size(84, 34) };
    private readonly Button _cancelButton = new() { Text = "取消", Size = new Size(84, 34) };

    public SettingsForm(AppSettings settings, DownloadHistory history)
    {
        _settings = settings;
        _history = history;
        _excluded = new HashSet<string>(settings.ExcludedFileIds);
        _keywords = new List<string>(settings.IgnoreKeywords);

        Text = "設定";
        AppIcon.Apply(this);
        Theme.ApplyForm(this);
        BackColor = Theme.Surface;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(ContentWidth + Pad * 2, 800);

        BuildLayout();
        ClientSize = new Size(ContentWidth + Pad * 2, _contentBottom + 28 + FooterHeight);
        // Fonts and DPI scaling can make the measured layout taller than planned, so fit the
        // dialog to where its controls actually ended up once it is about to be shown.
        Load += (_, _) =>
        {
            var bottom = 0;
            foreach (Control control in Controls)
            {
                if (control.Dock == DockStyle.None)
                {
                    bottom = Math.Max(bottom, control.Bottom);
                }
            }

            var footer = Controls.OfType<Panel>().First(p => p.Dock == DockStyle.Bottom);
            ClientSize = new Size(ClientSize.Width, bottom + 20 + footer.Height);
        };

        _folderField.Box.Text = settings.DownloadDirectory;
        _folderField.Box.ReadOnly = true;
        _folderField.Box.BackColor = Theme.Surface;
        _urlField.Box.Text = settings.SourcePageUrl;
        _urlField.Placeholder = "貼上列出 Google Drive 影片連結的網頁網址";
        _keywordField.Placeholder = "輸入關鍵字";
        _skipDownloaded.Checked = settings.SkipAlreadyDownloaded;
        _concurrent.Value = settings.MaxConcurrentDownloads;
        _weekly.Checked = settings.WeeklyAutoSync;
        _lastSync.Text = settings.LastSyncUtc is DateTime last ? $"上次讀取：{last.ToLocalTime():yyyy/MM/dd HH:mm}" : "尚未讀取過";
        RenderTags();
        SetListTitle();

        Shown += async (_, _) =>
        {
            // Do not start with the read-only folder path focused and fully selected.
            _folderField.Box.Select(0, 0);
            ActiveControl = _list;
            if (!string.IsNullOrWhiteSpace(_urlField.Box.Text))
            {
                await LoadListAsync();
            }
        };
    }

    private void BuildLayout()
    {
        var y = 18;
        y = Section("下載資料夾", y);
        Place(_folderField, Pad, y, ContentWidth - _folderButton.Width - 8);
        Place(_folderButton, Pad + ContentWidth - _folderButton.Width, y);
        Theme.StyleSecondaryButton(_folderButton);
        _folderButton.Click += (_, _) => BrowseFolder();
        y += 36 + 24;

        y = Section("來源頁面", y);
        Place(_urlField, Pad, y, ContentWidth - _readButton.Width - 8);
        Place(_readButton, Pad + ContentWidth - _readButton.Width, y);
        Theme.StylePrimaryButton(_readButton);
        _readButton.Click += async (_, _) => await LoadListAsync();
        y += 36 + 6;
        Place(_urlStatus, Pad, y, ContentWidth);
        Theme.StyleCaption(_urlStatus);
        _urlStatus.Text = "網址只存在這台電腦的設定檔，不會寫進程式。";
        y += 18 + 18;

        y = Section("忽略關鍵字", y);
        Place(_tags, Pad, y, ContentWidth - _keywordField.Width - _addKeywordButton.Width - 16);
        _tags.BackColor = Theme.Surface;
        Place(_keywordField, Pad + ContentWidth - _keywordField.Width - _addKeywordButton.Width - 8, y);
        Place(_addKeywordButton, Pad + ContentWidth - _addKeywordButton.Width, y);
        Theme.StyleSecondaryButton(_addKeywordButton);
        _addKeywordButton.Click += (_, _) => AddKeyword();
        _keywordField.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                AddKeyword();
            }
        };
        y += 30 + 6;
        y = Caption("標題包含這些文字的影片一律略過，之後頁面新增的同類影片也會自動略過。", y);
        y += 16;

        _listTitle.Font = Theme.SectionFont;
        _listTitle.ForeColor = Theme.TextPrimary;
        Place(_listTitle, Pad, y);
        _skipDownloaded.Font = Theme.BodyFont;
        Controls.Add(_skipDownloaded);
        _skipDownloaded.Location = new Point(Pad + ContentWidth - _skipDownloaded.PreferredSize.Width, y - 2);
        _skipDownloaded.CheckedChanged += (_, _) => RefreshStates();
        y += 24;
        Place(_list, Pad, y, ContentWidth);
        _list.Height = 232;
        _list.Font = Theme.BodyFont;
        _list.Columns.Add("不要下載", 72);
        _list.Columns.Add("標題", ContentWidth - 72 - 190 - 4 - SystemInformation.VerticalScrollBarWidth);
        _list.Columns.Add("狀態", 190);
        _list.ItemChecked += (_, e) => OnItemChecked(e.Item);
        y += 232 + 6;
        y = Caption("勾選＝不要下載（會記住這一部）。新出現在頁面上的影片預設會下載。", y);
        y += 18;

        y = Section("下載", y);
        var concurrentLabel = new Label { Text = "同時最多下載", AutoSize = true, Font = Theme.BodyFont, ForeColor = Theme.TextPrimary };
        Place(concurrentLabel, Pad, y + 4);
        Place(_concurrent, Pad + concurrentLabel.PreferredWidth + 8, y + 1);
        _concurrent.Font = Theme.BodyFont;
        var unit = new Label { Text = "部，其餘排隊", AutoSize = true, Font = Theme.BodyFont, ForeColor = Theme.TextSecondary };
        Place(unit, _concurrent.Right + 6, y + 4);
        y += 34;
        _weekly.Font = Theme.BodyFont;
        Place(_weekly, Pad, y);
        Theme.StyleCaption(_lastSync);
        Place(_lastSync, Pad + _weekly.PreferredSize.Width + 12, y + 3);
        y += 26;
        y = Caption("程式開著的時候才會自動讀取；若超過一週沒開，下次開啟時會立刻讀取一次。", y);
        _contentBottom = y;

        var footer = new Panel { Dock = DockStyle.Bottom, Height = FooterHeight, BackColor = Color.FromArgb(250, 251, 252) };
        footer.Controls.Add(Theme.MakeDivider(DockStyle.Top));
        Theme.StylePrimaryButton(_saveButton);
        Theme.StyleSecondaryButton(_cancelButton);
        footer.Controls.Add(_saveButton);
        footer.Controls.Add(_cancelButton);
        _saveButton.Location = new Point(ContentWidth + Pad - _saveButton.Width, 12);
        _cancelButton.Location = new Point(_saveButton.Left - 8 - _cancelButton.Width, 12);
        _saveButton.Click += (_, _) => SaveAndClose();
        _cancelButton.Click += (_, _) => Close();
        Controls.Add(footer);
        AcceptButton = null;
        CancelButton = _cancelButton;
    }

    private int Section(string title, int y)
    {
        var label = new Label { Text = title, AutoSize = true, Font = Theme.SectionFont, ForeColor = Theme.TextPrimary };
        Place(label, Pad, y);
        return y + 24;
    }

    private int Caption(string text, int y)
    {
        var label = new Label { Text = text, AutoSize = true };
        Theme.StyleCaption(label);
        Place(label, Pad, y);
        return y + Math.Max(18, label.PreferredHeight);
    }

    private void Place(Control control, int x, int y, int? width = null)
    {
        control.Location = new Point(x, y);
        if (width.HasValue)
        {
            control.Width = width.Value;
        }

        Controls.Add(control);
    }

    private void BrowseFolder()
    {
        using var dialog = new FolderBrowserDialog { SelectedPath = _folderField.Box.Text };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _folderField.Box.Text = dialog.SelectedPath;
            RefreshStates();
        }
    }

    private async Task LoadListAsync()
    {
        var url = _urlField.Box.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            _urlStatus.ForeColor = Theme.Danger;
            _urlStatus.Text = "請輸入完整的網頁網址（https://…）。";
            return;
        }

        _readButton.Enabled = false;
        _urlStatus.ForeColor = Theme.TextSecondary;
        _urlStatus.Text = "讀取中…";
        try
        {
            _videos = await SourcePage.ReadAsync(url, CancellationToken.None);
            PopulateList();
            _urlStatus.Text = _videos.Count == 0 ? "這個頁面上沒有找到 Google Drive 影片連結。" : $"讀取完成，頁面上有 {_videos.Count} 部影片。";
        }
        catch (Exception ex)
        {
            _urlStatus.ForeColor = Theme.Danger;
            _urlStatus.Text = $"讀取失敗：{ex.Message}";
        }
        finally
        {
            _readButton.Enabled = true;
        }
    }

    private void PopulateList()
    {
        _populating = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var video in _videos)
        {
            var item = new ListViewItem(string.Empty) { Tag = video, Checked = _excluded.Contains(video.FileId) };
            item.SubItems.Add(video.Title);
            item.SubItems.Add(string.Empty);
            _list.Items.Add(item);
        }

        _list.EndUpdate();
        _populating = false;
        RefreshStates();
    }

    private void OnItemChecked(ListViewItem item)
    {
        if (_populating || item.Tag is not SourceVideo video)
        {
            return;
        }

        if (item.Checked)
        {
            _excluded.Add(video.FileId);
        }
        else
        {
            _excluded.Remove(video.FileId);
        }

        RefreshStates();
    }

    private void RefreshStates()
    {
        var plan = SourcePage.Plan(_videos, WorkingSettings(), _history).ToDictionary(p => p.Video.FileId);
        foreach (ListViewItem item in _list.Items)
        {
            if (item.Tag is SourceVideo video && plan.TryGetValue(video.FileId, out var p))
            {
                item.SubItems[2].Text = p.StateText;
                item.ForeColor = p.ShouldDownload ? Theme.TextPrimary : Theme.TextMuted;
            }
        }

        SetListTitle(plan.Values.Count(p => p.ShouldDownload));
    }

    private void SetListTitle(int? toDownload = null)
    {
        _listTitle.Text = _videos.Count == 0
            ? "頁面上的影片"
            : $"頁面上的影片（{_videos.Count} 部，其中 {toDownload ?? 0} 部會下載）";
    }

    private void AddKeyword()
    {
        var keyword = _keywordField.Box.Text.Trim();
        if (keyword.Length > 0 && !_keywords.Contains(keyword, StringComparer.OrdinalIgnoreCase))
        {
            _keywords.Add(keyword);
            RenderTags();
            RefreshStates();
        }

        _keywordField.Box.Clear();
    }

    private void RenderTags()
    {
        _tags.SuspendLayout();
        foreach (Control c in _tags.Controls.Cast<Control>().ToList())
        {
            c.Dispose();
        }

        foreach (var keyword in _keywords)
        {
            var tag = new Label
            {
                Text = $"{keyword}  ×",
                AutoSize = true,
                Font = Theme.BodyFont,
                ForeColor = Theme.TextPrimary,
                BackColor = Theme.Track,
                Padding = new Padding(8, 5, 8, 5),
                Margin = new Padding(0, 0, 6, 0),
                Cursor = Cursors.Hand,
            };
            var captured = keyword;
            tag.Click += (_, _) =>
            {
                _keywords.Remove(captured);
                RenderTags();
                RefreshStates();
            };
            _tags.Controls.Add(tag);
        }

        if (_keywords.Count == 0)
        {
            var empty = new Label { Text = "（沒有設定）", AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
            Theme.StyleCaption(empty);
            _tags.Controls.Add(empty);
        }

        _tags.ResumeLayout();
    }

    private AppSettings WorkingSettings() => new()
    {
        DownloadDirectory = _folderField.Box.Text,
        SourcePageUrl = _urlField.Box.Text.Trim(),
        IgnoreKeywords = new List<string>(_keywords),
        ExcludedFileIds = new HashSet<string>(_excluded),
        MaxConcurrentDownloads = (int)_concurrent.Value,
        SkipAlreadyDownloaded = _skipDownloaded.Checked,
        WeeklyAutoSync = _weekly.Checked,
        LastSyncUtc = _settings.LastSyncUtc,
    };

    private void SaveAndClose()
    {
        var working = WorkingSettings();
        _settings.DownloadDirectory = working.DownloadDirectory;
        _settings.SourcePageUrl = working.SourcePageUrl;
        _settings.IgnoreKeywords = working.IgnoreKeywords;
        _settings.ExcludedFileIds = working.ExcludedFileIds;
        _settings.MaxConcurrentDownloads = working.MaxConcurrentDownloads;
        _settings.SkipAlreadyDownloaded = working.SkipAlreadyDownloaded;
        _settings.WeeklyAutoSync = working.WeeklyAutoSync;
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"設定儲存失敗：{ex.Message}", "設定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }
}
