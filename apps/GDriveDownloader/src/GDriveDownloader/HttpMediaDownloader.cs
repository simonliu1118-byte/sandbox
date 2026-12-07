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
/// Downloads a videoplayback URL the way the user does it by hand: one plain HTTP
/// GET for the whole file (range/ump stripped, text "next URL" bodies followed),
/// with the logged-in session's cookies and browser headers, streamed to disk.
///
/// Google may pace such a whole-file request at about twice the stream's bitrate
/// (seen on the user's machine: 106 KB/s video, 30 KB/s audio for a 2-hour file),
/// while Range requests on the same URL are served at full speed. So if the
/// whole-file request is slow after a short probe, the download continues from
/// the current offset with Range requests on the same URL, keeping what is
/// already on disk.
/// </summary>
internal static class HttpMediaDownloader
{
    private const int MaxUrlHops = 6;
    private const int BufferSize = 256 * 1024;
    private const long RangeChunkSize = 8L * 1024 * 1024;
    private const int FullModeMinBytesPerSecond = 1024 * 1024;
    private static readonly TimeSpan FullModeProbe = TimeSpan.FromSeconds(6);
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
        CancellationToken token,
        Action<string>? log = null)
    {
        url = VideoUrl.AsPlayerRequest(url);
        for (var hop = 0; hop < MaxUrlHops; hop++)
        {
            var (response, failure) = await SendAsync(url, cookieHeader, rangeStart: null, rangeEnd: null, token);
            if (failure != null)
            {
                return failure;
            }

            using (response)
            {
                var mediaType = response!.Content.Headers.ContentType?.MediaType ?? string.Empty;
                var contentLength = response.Content.Headers.ContentLength;

                // Manual step 5: the response may be a short text body holding the
                // real download URL instead of the media itself; follow it.
                if (IsTextResponse(mediaType, contentLength))
                {
                    var next = ExtractNextUrl(await response.Content.ReadAsStringAsync(token));
                    if (next is null)
                    {
                        return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = "伺服器回傳文字，但找不到下一個下載網址" };
                    }

                    log?.Invoke($"伺服器回傳轉址網址（{new Uri(next).Host}），跟著轉過去...");
                    url = next;
                    continue;
                }

                var finalUrl = response.RequestMessage?.RequestUri?.AbsoluteUri ?? url;
                return await DownloadMediaAsync(response, finalUrl, cookieHeader, destinationPath, onProgress, contentLength,
                    minAcceptableBytesPerSecond, warmupBeforeSpeedCheck, token, log);
            }
        }

        return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = "下載網址轉換次數過多" };
    }

    private static async Task<FetchOutcome> DownloadMediaAsync(
        HttpResponseMessage fullResponse,
        string url,
        string cookieHeader,
        string destinationPath,
        Action<long, double, long?>? onProgress,
        long? contentLength,
        int minAcceptableBytesPerSecond,
        TimeSpan warmupBeforeSpeedCheck,
        CancellationToken token,
        Action<string>? log)
    {
        var stopwatch = Stopwatch.StartNew();
        var progress = new ProgressReporter(onProgress, stopwatch, contentLength);
        var monitor = new SpeedMonitor(minAcceptableBytesPerSecond, warmupBeforeSpeedCheck);
        var canSwitchToRange = contentLength is > 0;
        long total = 0;

        await using var file = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);

        // Phase 1: the user's manual way, one request for the whole file.
        await using (var source = await fullResponse.Content.ReadAsStreamAsync(token))
        {
            var buffer = new byte[BufferSize];
            while (true)
            {
                var (read, failure) = await ReadAsync(source, buffer, token, total);
                if (failure != null)
                {
                    if (failure.Result == FetchResult.SlowAborted && canSwitchToRange)
                    {
                        log?.Invoke("完整下載連線停滯，改用分段下載...");
                        break;
                    }

                    return failure;
                }

                if (read == 0)
                {
                    progress.Report(total, force: true);
                    return Complete(total, contentLength);
                }

                await file.WriteAsync(buffer.AsMemory(0, read), token);
                total += read;
                progress.Report(total);

                if (canSwitchToRange && stopwatch.Elapsed >= FullModeProbe)
                {
                    var fullSpeed = total / stopwatch.Elapsed.TotalSeconds;
                    if (fullSpeed < FullModeMinBytesPerSecond && total < contentLength!.Value)
                    {
                        log?.Invoke($"完整下載約 {fullSpeed / 1024:0} KB/s，改用分段下載（已下載部分保留）...");
                        break;
                    }

                    canSwitchToRange = false;
                    log?.Invoke($"完整下載速度約 {fullSpeed / 1024:0} KB/s，維持完整下載。");
                }

                if (!canSwitchToRange && monitor.IsTooSlow(stopwatch.Elapsed, total))
                {
                    return new FetchOutcome { Result = FetchResult.SlowAborted, BytesWritten = total };
                }
            }
        }

        // Phase 2: Range requests on the same URL, continuing from the current offset.
        var rangeStartedAt = stopwatch.Elapsed;
        var rangeStartBytes = total;
        var reportedRangeSpeed = false;
        monitor.Restart(stopwatch.Elapsed, total);

        while (total < contentLength!.Value)
        {
            var end = Math.Min(total + RangeChunkSize, contentLength.Value) - 1;
            var (response, failure) = await SendAsync(url, cookieHeader, total, end, token);
            if (failure != null)
            {
                return new FetchOutcome { Result = failure.Result, ErrorMessage = failure.ErrorMessage, BytesWritten = total };
            }

            using (response)
            {
                if (response!.StatusCode != HttpStatusCode.PartialContent)
                {
                    return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = $"分段下載回應 HTTP {(int)response.StatusCode}", BytesWritten = total };
                }

                await using var source = await response.Content.ReadAsStreamAsync(token);
                var buffer = new byte[BufferSize];
                while (true)
                {
                    var (read, readFailure) = await ReadAsync(source, buffer, token, total);
                    if (readFailure != null)
                    {
                        return readFailure;
                    }

                    if (read == 0)
                    {
                        break;
                    }

                    await file.WriteAsync(buffer.AsMemory(0, read), token);
                    total += read;
                    progress.Report(total);

                    if (monitor.IsTooSlow(stopwatch.Elapsed, total))
                    {
                        return new FetchOutcome { Result = FetchResult.SlowAborted, BytesWritten = total };
                    }
                }
            }

            if (!reportedRangeSpeed && stopwatch.Elapsed - rangeStartedAt >= FullModeProbe)
            {
                reportedRangeSpeed = true;
                var rangeSpeed = (total - rangeStartBytes) / (stopwatch.Elapsed - rangeStartedAt).TotalSeconds;
                log?.Invoke($"分段下載速度約 {rangeSpeed / 1024:0} KB/s。");
            }

            if (total <= end)
            {
                return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = $"分段回應不完整：{total}/{end + 1}", BytesWritten = total };
            }
        }

        progress.Report(total, force: true);
        return Complete(total, contentLength);
    }

    private static FetchOutcome Complete(long total, long? contentLength)
    {
        if (contentLength is > 0 && total < contentLength.Value)
        {
            return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = $"檔案不完整：{total}/{contentLength.Value}", BytesWritten = total };
        }

        return new FetchOutcome { Result = FetchResult.Success, BytesWritten = total };
    }

    private static async Task<(HttpResponseMessage? Response, FetchOutcome? Failure)> SendAsync(
        string url, string cookieHeader, long? rangeStart, long? rangeEnd, CancellationToken token)
    {
        using var request = BuildRequest(url, cookieHeader);
        if (rangeStart.HasValue)
        {
            request.Headers.Range = new RangeHeaderValue(rangeStart, rangeEnd);
        }

        using var startupCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        startupCts.CancelAfter(StartupTimeout);

        HttpResponseMessage response;
        try
        {
            response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, startupCts.Token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return (null, new FetchOutcome { Result = FetchResult.Cancelled });
        }
        catch (OperationCanceledException)
        {
            return (null, new FetchOutcome { Result = FetchResult.Timeout, ErrorMessage = "等待回應逾時" });
        }
        catch (HttpRequestException ex)
        {
            return (null, new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = ex.Message });
        }

        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            return (null, new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = $"HTTP {status}" });
        }

        return (response, null);
    }

    private static async Task<(int Read, FetchOutcome? Failure)> ReadAsync(Stream source, byte[] buffer, CancellationToken token, long total)
    {
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        readCts.CancelAfter(StallTimeout);
        try
        {
            return (await source.ReadAsync(buffer, readCts.Token), null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return (0, new FetchOutcome { Result = FetchResult.Cancelled, BytesWritten = total });
        }
        catch (OperationCanceledException)
        {
            return (0, new FetchOutcome { Result = FetchResult.SlowAborted, ErrorMessage = "連線停滯", BytesWritten = total });
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException)
        {
            return (0, new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = ex.Message, BytesWritten = total });
        }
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
        if (!match.Success || !Uri.IsWellFormedUriString(match.Value, UriKind.Absolute))
        {
            return null;
        }

        // Keep the URL text exactly as sent (no Uri round-trip): signed query
        // values such as xpc=...%3D%3D must not be re-encoded or decoded.
        var next = match.Value;
        return next.Contains("videoplayback", StringComparison.OrdinalIgnoreCase) ? VideoUrl.Clean(next) : next;
    }

    private sealed class ProgressReporter
    {
        private readonly Action<long, double, long?>? _onProgress;
        private readonly Stopwatch _stopwatch;
        private readonly long? _total;
        private TimeSpan _last = -ProgressInterval;

        public ProgressReporter(Action<long, double, long?>? onProgress, Stopwatch stopwatch, long? total)
        {
            _onProgress = onProgress;
            _stopwatch = stopwatch;
            _total = total;
        }

        public void Report(long bytes, bool force = false)
        {
            var now = _stopwatch.Elapsed;
            if (!force && now - _last < ProgressInterval)
            {
                return;
            }

            _last = now;
            _onProgress?.Invoke(bytes, now.TotalSeconds, _total);
        }
    }

    /// <summary>Flags a source whose speed over a rolling window falls below the floor.</summary>
    private sealed class SpeedMonitor
    {
        private readonly int _minBytesPerSecond;
        private readonly TimeSpan _warmup;
        private TimeSpan _origin;
        private bool _started;
        private long _checkpointBytes;
        private TimeSpan _checkpointTime;

        public SpeedMonitor(int minBytesPerSecond, TimeSpan warmup)
        {
            _minBytesPerSecond = minBytesPerSecond;
            _warmup = warmup;
        }

        public void Restart(TimeSpan now, long bytes)
        {
            _origin = now;
            _started = false;
            _checkpointBytes = bytes;
            _checkpointTime = now;
        }

        public bool IsTooSlow(TimeSpan now, long bytes)
        {
            if (_minBytesPerSecond <= 0)
            {
                return false;
            }

            if (!_started)
            {
                if (now - _origin >= _warmup)
                {
                    _started = true;
                    _checkpointBytes = bytes;
                    _checkpointTime = now;
                }

                return false;
            }

            if (now - _checkpointTime < SpeedWindow)
            {
                return false;
            }

            var bytesPerSecond = (bytes - _checkpointBytes) / (now - _checkpointTime).TotalSeconds;
            _checkpointBytes = bytes;
            _checkpointTime = now;
            return bytesPerSecond < _minBytesPerSecond;
        }
    }
}
