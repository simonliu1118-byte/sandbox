namespace GDriveDownloader;

internal sealed class DownloadEngineResult
{
    public required bool Success { get; init; }

    public string? OutputPath { get; init; }

    public string? ErrorMessage { get; init; }

    public string? Title { get; init; }

    public static DownloadEngineResult Succeeded(string path, string title) => new() { Success = true, OutputPath = path, Title = title };

    public static DownloadEngineResult Failed(string message) => new() { Success = false, ErrorMessage = message };
}

internal static class DownloadEngine
{
    private const int MinAcceptableBytesPerSecond = 50 * 1024;
    private static readonly TimeSpan WarmupBeforeSpeedCheck = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ScanWindow = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan MaxPollWithoutNewCandidate = TimeSpan.FromSeconds(60);

    // The last-resort "accept whatever speed it gets" download must still catch a
    // genuine stall (0 B/s forever - a dead connection, not just a slow one): a
    // literal 0 floor previously disabled PumpStreamAsync's checkpoint entirely,
    // so a hung transfer never got detected and the UI just froze forever. This
    // floor is far below the normal 50 KB/s fallback threshold so it only trips
    // on a true stall, with a longer warmup to tolerate a slow-but-alive start.
    private const int MinStallBytesPerSecond = 2 * 1024;
    private static readonly TimeSpan StallWarmup = TimeSpan.FromSeconds(20);
    private const int MaxStallRetries = 3;

    public static async Task<DownloadEngineResult> RunAsync(
        string driveUrl,
        string outputDirectory,
        string? ffmpegPath,
        DownloadCallbacks callbacks,
        CancellationToken token)
    {
        var log = callbacks.Log;
        var fileId = DriveLink.TryGetFileId(driveUrl);
        if (fileId is null)
        {
            return DownloadEngineResult.Failed("無法從連結解析出 Google Drive 檔案 ID。");
        }

        callbacks.Phase?.Invoke(DownloadPhase.Analyzing);
        log("正在開啟 Google Drive 播放頁面並分析可用畫質...");

        // The scanner stays open and keeps playing (muted) in the background for
        // the whole download session instead of closing after the initial window:
        // continued playback naturally produces more videoplayback requests over
        // time (sometimes routed to a different edge server), which is a much
        // cheaper way to find an alternate download point for a slow source than
        // closing and re-navigating from scratch.
        using var scanner = new ScannerForm(fileId, ScanWindow, log);
        scanner.Show();
        await scanner.WaitUntilDoneAsync();

        if (token.IsCancellationRequested)
        {
            return DownloadEngineResult.Failed("已取消");
        }

        var initialCandidates = scanner.Candidates.ToList();
        var title = string.IsNullOrWhiteSpace(scanner.VideoTitle) ? fileId : DriveLink.StripVideoExtension(scanner.VideoTitle!);
        callbacks.Title?.Invoke(title);

        if (initialCandidates.Count == 0)
        {
            return DownloadEngineResult.Failed("沒有偵測到任何 videoplayback 來源，可能尚未登入、沒有權限，或影片無法播放。");
        }

        var videoGroups = initialCandidates
            .Where(c => c.Kind == StreamKind.Video)
            .GroupBy(c => c.Height ?? 0)
            .OrderByDescending(g => g.Key)
            .ToList();

        if (videoGroups.Count == 0)
        {
            return DownloadEngineResult.Failed("沒有偵測到視訊來源。");
        }

        // Within a tier, video-only (adaptive) streams go first; a progressive
        // "含音訊" stream of the same height stays as a fallback source.
        var bestVideoGroup = videoGroups[0].OrderBy(c => c.Label.Contains("含音訊") ? 1 : 0).ToList();
        var targetHeight = bestVideoGroup[0].Height;
        var initialAudioCandidates = initialCandidates
            .Where(c => c.Kind == StreamKind.Audio)
            .OrderBy(c => c.MimeType?.StartsWith("audio/mp4", StringComparison.OrdinalIgnoreCase) == true ? 0 : 1)
            .ToList();
        var hasAudio = initialAudioCandidates.Count > 0;
        callbacks.AudioAvailable?.Invoke(hasAudio);
        callbacks.Quality?.Invoke(bestVideoGroup[0].Label);

        log($"偵測到最高畫質：{bestVideoGroup[0].Label}（{bestVideoGroup.Count} 個候選來源，另有 {initialAudioCandidates.Count} 個音訊來源）。");

        var safeTitle = DriveLink.SafeFileName(title);
        callbacks.Phase?.Invoke(DownloadPhase.Downloading);
        var videoTempPath = Path.Combine(outputDirectory, $"{safeTitle}.video.tmp");
        var audioTempPath = Path.Combine(outputDirectory, $"{safeTitle}.audio.tmp");

        var videoTask = DownloadWithFallbackAsync(
            scanner,
            bestVideoGroup,
            videoTempPath,
            "視訊",
            log,
            callbacks.VideoProgress ?? (_ => { }),
            () => scanner.Candidates.Where(c => c.Kind == StreamKind.Video && c.Height == targetHeight).ToList(),
            token);

        var audioTask = hasAudio
            ? DownloadWithFallbackAsync(
                scanner,
                initialAudioCandidates,
                audioTempPath,
                "音訊",
                log,
                callbacks.AudioProgress ?? (_ => { }),
                () => scanner.Candidates.Where(c => c.Kind == StreamKind.Audio).ToList(),
                token)
            : null;

        if (audioTask != null)
        {
            await Task.WhenAll(videoTask, audioTask);
        }
        else
        {
            await videoTask;
        }

        var videoOutcome = videoTask.Result;
        if (videoOutcome.Result != FetchResult.Success)
        {
            TryDelete(videoTempPath);
            TryDelete(audioTempPath);
            return DownloadEngineResult.Failed($"視訊下載失敗：{videoOutcome.ErrorMessage}");
        }

        string? finalAudioPath = null;
        if (audioTask != null)
        {
            var audioOutcome = audioTask.Result;
            if (audioOutcome.Result == FetchResult.Success)
            {
                finalAudioPath = audioTempPath;
            }
            else
            {
                log($"音訊下載失敗，將只輸出視訊：{audioOutcome.ErrorMessage}");
                TryDelete(audioTempPath);
            }
        }

        var finalPath = MakeUniquePath(Path.Combine(outputDirectory, $"{safeTitle}.mp4"));

        if (finalAudioPath != null && ffmpegPath != null)
        {
            callbacks.Phase?.Invoke(DownloadPhase.Merging);
            log("正在合併視訊與音訊...");
            var (muxed, muxError) = await FfmpegMuxer.MuxAsync(
                ffmpegPath, videoTempPath, finalAudioPath, finalPath, VideoUrl.DurationSeconds(bestVideoGroup[0].Url), callbacks.MergeProgress, token);
            if (muxed)
            {
                TryDelete(videoTempPath);
                TryDelete(finalAudioPath);
                log("合併完成。");
            }
            else
            {
                // Keep both downloaded streams instead of throwing the audio away.
                TryDelete(finalPath);
                var audioKeepPath = MakeUniquePath(Path.Combine(outputDirectory, $"{safeTitle}.audio.m4a"));
                File.Move(videoTempPath, finalPath, overwrite: false);
                File.Move(finalAudioPath, audioKeepPath, overwrite: false);
                log($"合併失敗（{muxError}），已分別保留視訊檔與音訊檔：{Path.GetFileName(audioKeepPath)}");
            }
        }
        else
        {
            File.Move(videoTempPath, finalPath, overwrite: false);
            if (finalAudioPath != null)
            {
                log("找不到 ffmpeg，無法合併音訊，音訊已略過。");
                TryDelete(finalAudioPath);
            }
        }

        return DownloadEngineResult.Succeeded(finalPath, title);
    }

    /// <summary>
    /// Tries each known candidate for a quality tier; when the pool is exhausted
    /// and the most recent attempt was too slow, polls <paramref name="getLiveCandidates"/>
    /// (the still-playing scanner's growing candidate list) for anything new,
    /// up to <see cref="MaxPollWithoutNewCandidate"/> of waiting with no new
    /// candidate appearing, before finally accepting the last candidate at
    /// whatever speed it gets.
    /// </summary>
    private static async Task<FetchOutcome> DownloadWithFallbackAsync(
        ScannerForm scanner,
        List<VideoSourceCandidate> initialCandidates,
        string destinationPath,
        string kindLabel,
        Action<string> log,
        Action<StreamProgress> progress,
        Func<List<VideoSourceCandidate>> getLiveCandidates,
        CancellationToken token)
    {
        var candidates = new List<VideoSourceCandidate>(initialCandidates);
        var triedUrls = new HashSet<string>();
        var waitedWithoutNew = TimeSpan.Zero;
        VideoSourceCandidate? lastCandidate = null;

        while (true)
        {
            var next = candidates.FirstOrDefault(c => !triedUrls.Contains(c.Url));

            if (next is null)
            {
                var fresh = getLiveCandidates();
                var newOnes = fresh.Where(c => candidates.All(existing => existing.Url != c.Url)).ToList();

                if (newOnes.Count > 0)
                {
                    log($"{kindLabel}背景播放產生了 {newOnes.Count} 個新的候選來源，繼續嘗試...");
                    candidates.AddRange(newOnes);
                    waitedWithoutNew = TimeSpan.Zero;
                    continue;
                }

                if (waitedWithoutNew >= MaxPollWithoutNewCandidate)
                {
                    if (lastCandidate is null)
                    {
                        return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = "沒有可用來源" };
                    }

                    log($"{kindLabel}沒有找到較快的來源，改用慢速來源完整下載...");
                    return await DownloadWithStallRetryAsync(scanner, lastCandidate.Url, destinationPath, kindLabel, log, progress, token);
                }

                try
                {
                    await Task.Delay(PollInterval, token);
                }
                catch (OperationCanceledException)
                {
                    return new FetchOutcome { Result = FetchResult.Cancelled };
                }

                waitedWithoutNew += PollInterval;
                continue;
            }

            triedUrls.Add(next.Url);
            lastCandidate = next;
            waitedWithoutNew = TimeSpan.Zero;

            log($"正在下載{kindLabel}來源（{next.Label}）...");
            progress(new StreamProgress(0, null, 0));

            var outcome = await HttpMediaDownloader.DownloadAsync(
                next.Url,
                await scanner.GetCookieHeaderAsync(next.Url),
                destinationPath,
                MakeProgressHandler(progress),
                MinAcceptableBytesPerSecond,
                WarmupBeforeSpeedCheck,
                token,
                message => log($"{kindLabel}{message}"));

            if (outcome.Result == FetchResult.Success || token.IsCancellationRequested)
            {
                return outcome;
            }

            log(outcome.Result == FetchResult.SlowAborted
                ? $"{kindLabel}來源速度過慢，嘗試下一個來源..."
                : $"{kindLabel}來源失敗（{outcome.ErrorMessage}），嘗試下一個來源...");
        }
    }

    /// <summary>
    /// Last-resort download of a single already-known-slow URL: tolerates a very
    /// low but non-zero speed (see <see cref="MinStallBytesPerSecond"/>) so a
    /// merely slow source still finishes, while a connection that stalls outright
    /// is retried instead of freezing the UI with no progress and no error.
    /// </summary>
    private static async Task<FetchOutcome> DownloadWithStallRetryAsync(
        ScannerForm scanner,
        string url,
        string destinationPath,
        string kindLabel,
        Action<string> log,
        Action<StreamProgress> progress,
        CancellationToken token)
    {
        for (var attempt = 1; attempt <= MaxStallRetries; attempt++)
        {
            var outcome = await HttpMediaDownloader.DownloadAsync(
                url,
                await scanner.GetCookieHeaderAsync(url),
                destinationPath,
                MakeProgressHandler(progress),
                MinStallBytesPerSecond,
                StallWarmup,
                token,
                message => log($"{kindLabel}{message}"));

            if (outcome.Result != FetchResult.SlowAborted || token.IsCancellationRequested)
            {
                return outcome;
            }

            log(attempt < MaxStallRetries
                ? $"{kindLabel}下載停滯，重試第 {attempt + 1} 次..."
                : $"{kindLabel}下載停滯，重試 {MaxStallRetries} 次後仍然失敗。");
        }

        return new FetchOutcome { Result = FetchResult.HttpError, ErrorMessage = "下載停滯，重試多次仍失敗" };
    }

    /// <summary>
    /// Turns raw byte/elapsed-time/content-length samples into <see cref="StreamProgress"/>,
    /// with speed measured over the last few seconds so the remaining-time estimate
    /// follows the current rate (e.g. after switching to Range requests).
    /// </summary>
    private static Action<long, double, long?> MakeProgressHandler(Action<StreamProgress> progress)
    {
        var samples = new Queue<(double Seconds, long Bytes)>();
        return (bytes, seconds, contentLength) =>
        {
            samples.Enqueue((seconds, bytes));
            while (samples.Count > 2 && seconds - samples.Peek().Seconds > 3)
            {
                samples.Dequeue();
            }

            var (oldSeconds, oldBytes) = samples.Peek();
            var span = seconds - oldSeconds;
            var speed = span > 0.2 ? (bytes - oldBytes) / span : (seconds > 0 ? bytes / seconds : 0);
            progress(new StreamProgress(bytes, contentLength is > 0 ? contentLength : null, speed));
        };
    }

    private static string MakeUniquePath(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }

        var directory = Path.GetDirectoryName(path)!;
        var nameWithoutExt = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);

        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(directory, $"{nameWithoutExt} ({i}){ext}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }
    }

    private static void TryDelete(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // best effort cleanup
        }
    }

}
