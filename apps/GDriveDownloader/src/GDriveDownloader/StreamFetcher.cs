using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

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

internal sealed class StreamFetcher : IDisposable
{
    private readonly WebView2 _webView = new();
    private readonly Form _hostForm;
    private DevToolsSession? _dts;

    public StreamFetcher()
    {
        _hostForm = new Form
        {
            ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.FixedToolWindow,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-3000, -3000),
            Size = new Size(400, 300),
        };
        _hostForm.Controls.Add(_webView);
        _hostForm.Show();
    }

    public async Task InitializeAsync()
    {
        if (_dts != null)
        {
            return;
        }

        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: AppPaths.WebView2ProfileDir);
        await _webView.EnsureCoreWebView2Async(env);
        _webView.CoreWebView2.Settings.UserAgent = BrowserIdentity.DesktopChromeUserAgent;
        _dts = new DevToolsSession(_webView.CoreWebView2);
    }

    /// <summary>
    /// Downloads a videoplayback URL via WebView2's native download engine
    /// (CoreWebView2.DownloadStarting / CoreWebView2DownloadOperation) instead of
    /// the previous approach, which drove bytes through Chrome DevTools Protocol
    /// directly: Fetch.takeResponseBodyAsStream to grab the intercepted response
    /// body as a stream, then IO.read in a loop to pull bytes out of it.
    ///
    /// That CDP body-streaming path turned out to have a hard, deterministic
    /// stall: completely unrelated downloads (different files, different
    /// sessions) all froze at the exact same byte count. A real network slowdown
    /// stalls at a different, essentially random point every time - a fixed stall
    /// point across unrelated transfers means a fixed-size internal buffer/pipe on
    /// that specific CDP code path, not a network problem, and no amount of
    /// retry/backoff logic on our side can fix a bug inside that pipe.
    ///
    /// videoplayback responses are served as plain "video/mp4" with no
    /// Content-Disposition, so a plain Navigate() just plays the video inline
    /// instead of downloading it, and a client-side "&lt;a download&gt;" trick is
    /// unreliable for a cross-origin URL like this (browsers only honor the
    /// download attribute across origins when the response already says
    /// attachment). So instead we use Fetch.enable with requestStage "Response"
    /// purely to add a Content-Disposition: attachment response header, then
    /// Fetch.continueResponse to hand the (header-only-modified) response back to
    /// Chromium's own normal navigation/download pipeline - the exact same one a
    /// real user's browser uses for an ordinary download, which is not subject to
    /// the CDP body-interception stall above since we never touch the body via
    /// CDP at all (continueResponse only rewrites headers; it does not go through
    /// takeResponseBodyAsStream/IO.read).
    /// </summary>
    public async Task<FetchOutcome> DownloadAsync(
        string url,
        string destinationPath,
        Action<long, double, long?>? onProgress,
        int minAcceptableBytesPerSecond,
        TimeSpan warmupBeforeSpeedCheck,
        CancellationToken token)
    {
        await InitializeAsync();

        try
        {
            if (File.Exists(destinationPath))
            {
                File.Delete(destinationPath);
            }
        }
        catch
        {
            // best effort; DownloadStarting below still sets an explicit ResultFilePath
        }

        await _dts!.SendAsync("Fetch.enable", new
        {
            patterns = new[] { new { urlPattern = "*videoplayback*", requestStage = "Response" } },
        });

        using var headerSubscription = _dts.Subscribe("Fetch.requestPaused", async evt =>
        {
            var requestId = evt.TryGetProperty("requestId", out var idProp) ? idProp.GetString() : null;
            if (requestId is null)
            {
                return;
            }

            try
            {
                var headers = new List<object>();
                if (evt.TryGetProperty("responseHeaders", out var headersProp) && headersProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var header in headersProp.EnumerateArray())
                    {
                        var name = header.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
                        var value = header.TryGetProperty("value", out var valueProp) ? valueProp.GetString() : null;
                        if (name is null || string.Equals(name, "content-disposition", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        headers.Add(new { name, value = value ?? string.Empty });
                    }
                }

                headers.Add(new { name = "Content-Disposition", value = "attachment; filename=\"download\"" });

                await _dts.SendAsync("Fetch.continueResponse", new { requestId, responseHeaders = headers.ToArray() });
            }
            catch
            {
                try
                {
                    await _dts.SendAsync("Fetch.continueResponse", new { requestId });
                }
                catch
                {
                    // best effort; if even the unmodified continue fails the request is
                    // already stuck, and the startup timeout below will catch it.
                }
            }
        });

        var tcs = new TaskCompletionSource<FetchOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = false;
        CoreWebView2DownloadOperation? activeOperation = null;

        EventHandler<CoreWebView2DownloadStartingEventArgs>? startingHandler = null;
        startingHandler = (_, args) =>
        {
            _webView.CoreWebView2.DownloadStarting -= startingHandler;
            started = true;

            if (token.IsCancellationRequested)
            {
                args.Cancel = true;
                return;
            }

            var deferral = args.GetDeferral();
            args.ResultFilePath = destinationPath;
            args.Handled = true;

            var operation = args.DownloadOperation;
            activeOperation = operation;

            var stopwatch = Stopwatch.StartNew();
            var checkpointBytes = 0L;
            var checkpointTime = TimeSpan.Zero;
            var checkpointStarted = false;
            var abortedForSlow = false;

            operation.BytesReceivedChanged += (_, _) =>
            {
                var receivedBytes = operation.BytesReceived;
                var totalBytes = operation.TotalBytesToReceive;
                onProgress?.Invoke(receivedBytes, stopwatch.Elapsed.TotalSeconds, totalBytes > 0 ? (long?)totalBytes : null);

                if (minAcceptableBytesPerSecond <= 0 || abortedForSlow)
                {
                    return;
                }

                if (!checkpointStarted && stopwatch.Elapsed >= warmupBeforeSpeedCheck)
                {
                    checkpointStarted = true;
                    checkpointBytes = receivedBytes;
                    checkpointTime = stopwatch.Elapsed;
                }
                else if (checkpointStarted && stopwatch.Elapsed - checkpointTime >= TimeSpan.FromSeconds(5))
                {
                    var intervalBytes = receivedBytes - checkpointBytes;
                    var intervalSeconds = (stopwatch.Elapsed - checkpointTime).TotalSeconds;
                    var bytesPerSecond = intervalSeconds > 0 ? intervalBytes / intervalSeconds : 0;

                    if (bytesPerSecond < minAcceptableBytesPerSecond)
                    {
                        abortedForSlow = true;
                        operation.Cancel();
                        return;
                    }

                    checkpointBytes = receivedBytes;
                    checkpointTime = stopwatch.Elapsed;
                }
            };

            operation.StateChanged += (_, _) =>
            {
                switch (operation.State)
                {
                    case CoreWebView2DownloadState.Completed:
                        tcs.TrySetResult(new FetchOutcome { Result = FetchResult.Success, BytesWritten = operation.BytesReceived });
                        break;
                    case CoreWebView2DownloadState.Interrupted:
                        tcs.TrySetResult(abortedForSlow
                            ? new FetchOutcome { Result = FetchResult.SlowAborted, BytesWritten = operation.BytesReceived }
                            : new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = operation.InterruptReason.ToString(), BytesWritten = operation.BytesReceived });
                        break;
                }
            };

            deferral.Complete();
        };

        _webView.CoreWebView2.DownloadStarting += startingHandler;

        using var registration = token.Register(() =>
        {
            activeOperation?.Cancel();
            tcs.TrySetResult(new FetchOutcome { Result = FetchResult.Cancelled });
        });

        _webView.CoreWebView2.Navigate(url);

        // This timeout only guards "did a download ever start" (wrong URL,
        // network failure, DownloadStarting never fires at all). Once the
        // native download has actually started, a multi-GB video can
        // legitimately take far longer than 30s, so this deadline must not
        // apply to the whole transfer - only to the startup phase.
        var startupTimeoutTask = Task.Delay(TimeSpan.FromSeconds(30), CancellationToken.None);
        var firstCompleted = await Task.WhenAny(tcs.Task, startupTimeoutTask);
        if (firstCompleted == startupTimeoutTask && !tcs.Task.IsCompleted)
        {
            if (!started)
            {
                _webView.CoreWebView2.DownloadStarting -= startingHandler;
                tcs.TrySetResult(new FetchOutcome { Result = FetchResult.Timeout, ErrorMessage = "等待下載開始逾時" });
            }
            else
            {
                await tcs.Task;
            }
        }

        try
        {
            await _dts.SendAsync("Fetch.disable");
        }
        catch
        {
            // best effort cleanup
        }

        return await tcs.Task;
    }

    public void Dispose()
    {
        _hostForm.Close();
        _hostForm.Dispose();
    }
}
