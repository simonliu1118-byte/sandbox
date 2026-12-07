using System.Text.Json;

namespace GDriveDownloader;

/// <summary>
/// User settings, stored only on this machine (%LOCALAPPDATA%\GDriveDownloader\settings.json).
/// The source page URL lives here and never in code or the repository.
/// </summary>
internal sealed class AppSettings
{
    public const int MinConcurrent = 1;
    public const int MaxConcurrent = 5;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string DownloadDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    public string SourcePageUrl { get; set; } = string.Empty;

    public List<string> IgnoreKeywords { get; set; } = new();

    /// <summary>Drive file ids the user ticked as "不要下載".</summary>
    public HashSet<string> ExcludedFileIds { get; set; } = new();

    public int MaxConcurrentDownloads { get; set; } = 2;

    public bool SkipAlreadyDownloaded { get; set; } = true;

    public bool WeeklyAutoSync { get; set; } = true;

    public DateTime? LastSyncUtc { get; set; }

    public static string FilePath => Path.Combine(AppPaths.RootDir, "settings.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions);
                if (loaded != null)
                {
                    loaded.Normalize();
                    return loaded;
                }
            }
        }
        catch
        {
            // A corrupt settings file falls back to defaults rather than blocking startup.
        }

        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        path ??= FilePath;
        Normalize();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    public bool IsDueForWeeklySync(DateTime nowUtc) =>
        WeeklyAutoSync &&
        !string.IsNullOrWhiteSpace(SourcePageUrl) &&
        (LastSyncUtc is null || nowUtc - LastSyncUtc.Value >= TimeSpan.FromDays(7));

    private void Normalize()
    {
        MaxConcurrentDownloads = Math.Clamp(MaxConcurrentDownloads, MinConcurrent, MaxConcurrent);
        IgnoreKeywords = IgnoreKeywords
            .Select(k => k.Trim())
            .Where(k => k.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        ExcludedFileIds ??= new HashSet<string>();
        if (string.IsNullOrWhiteSpace(DownloadDirectory))
        {
            DownloadDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }
    }
}
