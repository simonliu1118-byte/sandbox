using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace GDriveDownloader;

internal enum FetchResult
{
    Success,
    HttpError,
    Timeout,
    Cancelled,
    SlowAborted,
}

internal sealed class FetchOutcome
{
    public required FetchResult Result { get; init; }

    public string? ErrorMessage { get; init; }

    public long BytesWritten { get; init; }
}

/// <summary>
/// Downloads a videoplayback URL the same way the user does it by hand: one plain
/// HTTP GET for the whole file (range/ump already stripped), sent with the
/// logged-in session's cookies and the same browser headers, streamed straight to
/// disk. Without the cookies/Referer/Origin Google answers 403.
/// </summary>
internal static class HttpMediaDownloader
{
    private const int MaxUrlHops = 6;
    private const int BufferSize = 256 * 1024;
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SpeedWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(200);

    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        AllowAutoRedirect = true,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public static async Task<FetchOutcome> DownloadAsync(
        string url,
        string cookieHeader,
        string destinationPath,
        Action<long, double, long?>? onProgress,
        int minAcceptableBytesPerSecond,
        TimeSpan warmupBeforeSpeedCheck,
        CancellationToken token)
    {
        for (var hop = 0; hop < MaxUrlHops; hop++)
        {
            using var request = BuildRequest(url, cookieHeader);
            using var startupCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            startupCts.CancelAfter(StartupTimeout);

            HttpResponseMessage response;
            try
            {
                response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, startupCts.Token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return new FetchOutcome { Result = FetchResult.Cancelled };
            }
            catch (OperationCanceledException)
            {
                return new FetchOutcome { Result = FetchResult.Timeout, ErrorMessage = "等待回應逾時" };
            }
            catch (HttpRequestException ex)
            {
                return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = ex.Message };
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = $"HTTP {(int)response.StatusCode}" };
                }

                var mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
                var contentLength = response.Content.Headers.ContentLength;

                // Manual step 5: sometimes the response is not the media but a short
                // text body containing the real download URL; follow it.
                if (IsTextResponse(mediaType, contentLength))
                {
                    var body = await response.Content.ReadAsStringAsync(token);
                    var next = ExtractNextUrl(body);
                    if (next is null)
                    {
                        return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = "伺服器回傳文字，但找不到下一個下載網址" };
                    }

                    url = next;
                    continue;
                }

                return await PumpAsync(response, destinationPath, onProgress, contentLength, minAcceptableBytesPerSecond, warmupBeforeSpeedCheck, token);
            }
        }

        return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = "下載網址轉換次數過多" };
    }

    private static HttpRequestMessage BuildRequest(string url, string cookieHeader)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url)
        {
            // Match what a desktop browser negotiates instead of HttpClient's HTTP/1.1 default.
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        request.Headers.TryAddWithoutValidation("User-Agent", BrowserIdentity.DesktopChromeUserAgent);
        request.Headers.TryAddWithoutValidation("Referer", "https://drive.google.com/");
        request.Headers.TryAddWithoutValidation("Origin", "https://drive.google.com");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
        if (!string.IsNullOrEmpty(cookieHeader))
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
        }

        return request;
    }

    internal static bool IsTextResponse(string mediaType, long? contentLength)
    {
        if (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
            mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var isMedia = mediaType.Contains("video", StringComparison.OrdinalIgnoreCase) ||
                      mediaType.Contains("audio", StringComparison.OrdinalIgnoreCase);
        return !isMedia && contentLength is > 0 and < 16384;
    }

    internal static string? ExtractNextUrl(string body)
    {
        var normalized = body.Replace("&amp;", "&").Replace("\\u0026", "&");
        var match = Regex.Match(normalized, @"https?://[^\s""'<>]+");
        if (!match.Success || !Uri.TryCreate(match.Value, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var next = uri.ToString();
        return next.Contains("videoplayback", StringComparison.OrdinalIgnoreCase) ? VideoUrl.Clean(next) : next;
    }

    private static async Task<FetchOutcome> PumpAsync(
        HttpResponseMessage response,
        string destinationPath,
        Action<long, double, long?>? onProgress,
        long? contentLength,
        int minAcceptableBytesPerSecond,
        TimeSpan warmupBeforeSpeedCheck,
        CancellationToken token)
    {
        long total = 0;
        var stopwatch = Stopwatch.StartNew();
        var lastProgress = -ProgressInterval;
        var checkpointStarted = false;
        var checkpointBytes = 0L;
        var checkpointTime = TimeSpan.Zero;
        var buffer = new byte[BufferSize];

        await using var source = await response.Content.ReadAsStreamAsync(token);
        await using var file = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);

        while (true)
        {
            int read;
            using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                readCts.CancelAfter(StallTimeout);
                try
                {
                    read = await source.ReadAsync(buffer, readCts.Token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return new FetchOutcome { Result = FetchResult.Cancelled, BytesWritten = total };
                }
                catch (OperationCanceledException)
                {
                    return new FetchOutcome { Result = FetchResult.SlowAborted, ErrorMessage = "連線停滯", BytesWritten = total };
                }
                catch (IOException ex)
                {
                    return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = ex.Message, BytesWritten = total };
                }
            }

            if (read == 0)
            {
                break;
            }

            await file.WriteAsync(buffer.AsMemory(0, read), token);
            total += read;

            var now = stopwatch.Elapsed;
            if (now - lastProgress >= ProgressInterval)
            {
                lastProgress = now;
                onProgress?.Invoke(total, now.TotalSeconds, contentLength);
            }

            if (minAcceptableBytesPerSecond <= 0)
            {
                continue;
            }

            if (!checkpointStarted)
            {
                if (now >= warmupBeforeSpeedCheck)
                {
                    checkpointStarted = true;
                    checkpointBytes = total;
                    checkpointTime = now;
                }
            }
            else if (now - checkpointTime >= SpeedWindow)
            {
                var bytesPerSecond = (total - checkpointBytes) / (now - checkpointTime).TotalSeconds;
                if (bytesPerSecond < minAcceptableBytesPerSecond)
                {
                    return new FetchOutcome { Result = FetchResult.SlowAborted, BytesWritten = total };
                }

                checkpointBytes = total;
                checkpointTime = now;
            }
        }

        onProgress?.Invoke(total, stopwatch.Elapsed.TotalSeconds, contentLength);

        if (contentLength is > 0 && total < contentLength.Value)
        {
            return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = $"檔案不完整：{total}/{contentLength.Value}", BytesWritten = total };
        }

        return new FetchOutcome { Result = FetchResult.Success, BytesWritten = total };
    }
}
