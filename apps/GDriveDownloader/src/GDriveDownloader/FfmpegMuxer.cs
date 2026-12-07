using System.Diagnostics;
using System.Globalization;

namespace GDriveDownloader;

internal static class FfmpegMuxer
{
    /// <summary>
    /// Copies the video stream of <paramref name="videoPath"/> and the audio stream
    /// of <paramref name="audioPath"/> into one mp4 without re-encoding.
    /// Both redirected pipes are read while ffmpeg runs: an unread pipe fills up
    /// (a few KB on Windows) and ffmpeg then blocks forever on its next write.
    /// stdout carries ffmpeg's -progress key=value lines, used for the merge bar.
    /// </summary>
    public static async Task<(bool Success, string Error)> MuxAsync(
        string ffmpegPath,
        string videoPath,
        string audioPath,
        string outputPath,
        double? durationSeconds,
        Action<double?>? onProgress,
        CancellationToken token)
    {
        var psi = new ProcessStartInfo(ffmpegPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in new[]
        {
            "-hide_banner", "-nostdin", "-loglevel", "error", "-nostats", "-progress", "pipe:1", "-y",
            "-i", videoPath, "-i", audioPath,
            "-map", "0:v:0", "-map", "1:a:0", "-c", "copy",
            outputPath,
        })
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        process.Start();
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var progressTask = ReadProgressAsync(process.StandardOutput, durationSeconds, onProgress);

        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // already exited
            }

            throw;
        }

        await progressTask;
        var stderr = (await stderrTask).Trim();
        var ok = process.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0;
        if (ok)
        {
            onProgress?.Invoke(1);
        }

        return (ok, ok ? string.Empty : $"ffmpeg 結束代碼 {process.ExitCode}：{(stderr.Length > 500 ? stderr[^500..] : stderr)}");
    }

    internal static async Task ReadProgressAsync(TextReader reader, double? durationSeconds, Action<double?>? onProgress)
    {
        string? line;
        while ((line = await reader.ReadLineAsync()) != null)
        {
            // "out_time_us=12345678"; older builds also emit out_time_ms with the same microsecond value.
            if (!line.StartsWith("out_time_us=", StringComparison.Ordinal) || onProgress is null)
            {
                continue;
            }

            if (durationSeconds is not > 0 ||
                !long.TryParse(line.AsSpan("out_time_us=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var micros))
            {
                onProgress(null);
                continue;
            }

            onProgress(Math.Clamp(micros / 1_000_000.0 / durationSeconds.Value, 0, 1));
        }
    }
}
