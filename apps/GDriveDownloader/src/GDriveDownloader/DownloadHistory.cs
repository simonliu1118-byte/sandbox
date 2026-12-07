using System.Text.Json;

namespace GDriveDownloader;

internal sealed class DownloadRecord
{
    public string Title { get; set; } = string.Empty;

    public string OutputPath { get; set; } = string.Empty;

    public DateTime CompletedUtc { get; set; }
}

/// <summary>
/// Which Drive files have already been downloaded, so source-page sync doesn't
/// queue them again (%LOCALAPPDATA%\GDriveDownloader\history.json).
/// </summary>
internal sealed class DownloadHistory
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _path;
    private readonly Dictionary<string, DownloadRecord> _records;
    private readonly object _gate = new();

    private DownloadHistory(string path, Dictionary<string, DownloadRecord> records)
    {
        _path = path;
        _records = records;
    }

    public static string DefaultPath => Path.Combine(AppPaths.RootDir, "history.json");

    public static DownloadHistory Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
            {
                var records = JsonSerializer.Deserialize<Dictionary<string, DownloadRecord>>(File.ReadAllText(path), JsonOptions);
                if (records != null)
                {
                    return new DownloadHistory(path, records);
                }
            }
        }
        catch
        {
            // Unreadable history: start empty; the file-exists check below still applies.
        }

        return new DownloadHistory(path, new Dictionary<string, DownloadRecord>());
    }

    public void Record(string fileId, string title, string outputPath)
    {
        lock (_gate)
        {
            _records[fileId] = new DownloadRecord { Title = title, OutputPath = outputPath, CompletedUtc = DateTime.UtcNow };
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_records, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
    }

    /// <summary>
    /// Downloaded by this program before, or a file with the same name already in
    /// the download folder (covers videos the user saved by hand earlier).
    /// </summary>
    public bool IsDownloaded(string fileId, string title, string downloadDirectory)
    {
        lock (_gate)
        {
            if (_records.ContainsKey(fileId))
            {
                return true;
            }
        }

        var fileName = DriveLink.SafeFileName(DriveLink.StripVideoExtension(title)) + ".mp4";
        return File.Exists(Path.Combine(downloadDirectory, fileName));
    }
}
