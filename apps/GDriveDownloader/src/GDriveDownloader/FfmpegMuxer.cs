using System.Diagnostics;

namespace GDriveDownloader;

internal static class FfmpegMuxer
{
    /// <summary>
    /// Copies the video stream of <paramref name="videoPath"/> and the audio stream
    /// of <paramref name="audioPath"/> into one mp4 without re-encoding.
    /// stderr is drained while ffmpeg runs: an unread redirected pipe fills up
    /// (a few KB on Windows) and ffmpeg then blocks forever on its next write.
    /// </summary>
    public static async Task<(bool Success, string Error)> MuxAsync(
        string ffmpegPath, string videoPath, string audioPath, string outputPath, CancellationToken token)
    {
        var psi = new ProcessStartInfo(ffmpegPath)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in new[]
        {
            "-hide_banner", "-nostdin", "-loglevel", "error", "-y",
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

        var stderr = (await stderrTask).Trim();
        var ok = process.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0;
        return (ok, ok ? string.Empty : $"ffmpeg 結束代碼 {process.ExitCode}：{(stderr.Length > 500 ? stderr[^500..] : stderr)}");
    }
}
