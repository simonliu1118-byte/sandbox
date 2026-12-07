using System.Net;
using System.Text.RegularExpressions;

namespace GDriveDownloader;

internal sealed record SourceVideo(string FileId, string Title);

internal sealed record PlannedVideo(SourceVideo Video, bool Excluded, string? MatchedKeyword, bool AlreadyDownloaded, bool ShouldDownload)
{
    public string StateText =>
        Excluded ? "不要下載" :
        MatchedKeyword != null ? $"略過（關鍵字：{MatchedKeyword}）" :
        AlreadyDownloaded ? "已下載" :
        "未下載";
}

/// <summary>
/// Reads the user's source page (e.g. a Google Sites page listing Drive video
/// links) and decides which of its videos should be queued.
/// </summary>
internal static class SourcePage
{
    private static readonly HttpClient Client = CreateClient();

    public static async Task<List<SourceVideo>> ReadAsync(string pageUrl, CancellationToken token)
    {
        using var response = await Client.GetAsync(pageUrl, token);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(token));
    }

    /// <summary>All Drive file links on the page with their link text, in page order, one per file.</summary>
    public static List<SourceVideo> Parse(string html)
    {
        var videos = new List<SourceVideo>();
        var seen = new HashSet<string>();
        foreach (Match m in Regex.Matches(html, @"<a\b[^>]*?\bhref\s*=\s*""([^""]*)""[^>]*>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var href = WebUtility.HtmlDecode(m.Groups[1].Value);
            href = UnwrapGoogleRedirect(href);
            if (!href.Contains("drive.google.com", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fileId = DriveLink.TryGetFileId(href);
            if (fileId is null || !seen.Add(fileId))
            {
                continue;
            }

            var text = WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, "<[^>]+>", " "));
            text = Regex.Replace(text, @"\s+", " ").Trim();
            videos.Add(new SourceVideo(fileId, text.Length > 0 ? text : fileId));
        }

        return videos;
    }

    public static List<PlannedVideo> Plan(IEnumerable<SourceVideo> videos, AppSettings settings, DownloadHistory history)
    {
        var plan = new List<PlannedVideo>();
        foreach (var video in videos)
        {
            var excluded = settings.ExcludedFileIds.Contains(video.FileId);
            var keyword = settings.IgnoreKeywords.FirstOrDefault(k => video.Title.Contains(k, StringComparison.OrdinalIgnoreCase));
            var downloaded = history.IsDownloaded(video.FileId, video.Title, settings.DownloadDirectory);
            var shouldDownload = !excluded && keyword is null && !(settings.SkipAlreadyDownloaded && downloaded);
            plan.Add(new PlannedVideo(video, excluded, keyword, downloaded, shouldDownload));
        }

        return plan;
    }

    private static string UnwrapGoogleRedirect(string href)
    {
        // Sites sometimes routes outbound links through https://www.google.com/url?q=<target>.
        var match = Regex.Match(href, @"^https?://(www\.)?google\.com/url\?(?:.*&)?q=([^&]+)", RegexOptions.IgnoreCase);
        return match.Success ? Uri.UnescapeDataString(match.Groups[2].Value) : href;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BrowserIdentity.DesktopChromeUserAgent);
        return client;
    }
}
