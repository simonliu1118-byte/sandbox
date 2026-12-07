using System.Text.RegularExpressions;

namespace GDriveDownloader;

internal static class DriveLink
{
    public static string? TryGetFileId(string url)
    {
        var match = Regex.Match(url, @"/d/([a-zA-Z0-9_-]{10,})");
        if (match.Success)
        {
            return match.Groups[1].Value;
        }

        match = Regex.Match(url, @"[?&]id=([a-zA-Z0-9_-]{10,})");
        return match.Success ? match.Groups[1].Value : null;
    }

    public static string ViewUrl(string fileId) => $"https://drive.google.com/file/d/{fileId}/view";

    /// <summary>The output file name used for a video title, without extension.</summary>
    public static string SafeFileName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = title.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var result = new string(chars).Trim();
        return string.IsNullOrWhiteSpace(result) ? "GDriveVideo" : result;
    }

    /// <summary>
    /// Drive's page title is the uploaded file name ("2026精兵虎豹騎-20260616.mp4");
    /// drop a trailing video extension so the output isn't "…mp4.mp4".
    /// </summary>
    public static string StripVideoExtension(string title)
    {
        foreach (var ext in new[] { ".mp4", ".mov", ".mkv", ".m4v", ".webm", ".avi" })
        {
            if (title.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                return title[..^ext.Length];
            }
        }

        return title;
    }
}
