using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace GDriveDownloader;

/// <summary>
/// Downloads a newer formal Release, checks its SHA-256, unpacks it under Temp and replaces this
/// program's files once it exits (same flow as CYERPAutoInput). Only the files in the package
/// (GDriveDownloader.exe, ffmpeg.exe) are replaced; logs, Temp and the settings／history in
/// %LOCALAPPDATA% stay as they are.
/// </summary>
internal sealed class AppUpdater(Action<string> log)
{
    private const string Program = "GDriveDownloader";
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(Program, AppVersionInfo.Version));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    private static string TempDir => Path.Combine(AppContext.BaseDirectory, "Temp");

    /// <summary>Where the update script leaves its outcome for the next start.</summary>
    public static string OutcomePath => Path.Combine(TempDir, "update-result.txt");

    /// <summary>The program folder of an unpacked newer Release, ready to be put in place; null when there is none.</summary>
    public async Task<(ReleaseOffer Offer, string Folder)?> PrepareAsync(CancellationToken token, Action<ReleaseOffer>? found = null)
    {
        var current = Version.Parse(AppVersionInfo.Version);
        var json = await Http.GetStringAsync(UpdateCheck.ReleasesUrl, token);
        if (UpdateCheck.Newest(json, current) is not { } offer)
        {
            log($"自動更新：沒有比 V{current.ToString(3)} 新的正式版。");
            return null;
        }

        log($"自動更新：發現新版 V{offer.Version.ToString(3)}，下載中。");
        found?.Invoke(offer);

        var work = Path.Combine(TempDir, $"update-V{offer.Version.ToString(3)}");
        if (Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }

        Directory.CreateDirectory(work);
        var zip = Path.Combine(work, offer.ZipName);
        var checksum = await Http.GetStringAsync(offer.ChecksumUrl, token);
        var expected = UpdateCheck.ExpectedSha256(checksum, offer.ZipName)
            ?? throw new InvalidDataException("Release 的 SHA-256 檔讀不到這個 zip 的雜湊");
        await using (var source = await Http.GetStreamAsync(offer.ZipUrl, token))
        await using (var target = File.Create(zip))
        {
            await source.CopyToAsync(target, token);
        }

        string actual;
        await using (var stream = File.OpenRead(zip))
        {
            actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).ToLowerInvariant();
        }

        if (actual != expected)
        {
            throw new InvalidDataException($"下載的更新檔 SHA-256 不符（應為 {expected[..12]}…，實際 {actual[..12]}…）");
        }

        var unpacked = Path.Combine(work, "unpacked");
        ZipFile.ExtractToDirectory(zip, unpacked);
        var folder = Path.Combine(unpacked, Program);
        if (!File.Exists(Path.Combine(folder, Program + ".exe")))
        {
            throw new InvalidDataException($"更新檔裡沒有 {Program}/{Program}.exe");
        }

        log($"自動更新：V{offer.Version.ToString(3)} 已下載並核對 SHA-256（{actual[..12]}…）。");
        return (offer, folder);
    }

    /// <summary>The outcome of the last update, once: the file is removed when read.</summary>
    public UpdateOutcome? TakeOutcome()
    {
        try
        {
            if (!File.Exists(OutcomePath))
            {
                return null;
            }

            var outcome = UpdateOutcome.Parse(File.ReadAllText(OutcomePath));
            File.Delete(OutcomePath);
            return outcome;
        }
        catch (Exception ex)
        {
            log($"自動更新：讀不到上次更新結果（{ex.Message}）。");
            return null;
        }
    }

    /// <summary>Removes update folders left over from earlier runs (never the outcome file).</summary>
    public static void CleanLeftovers()
    {
        try
        {
            if (!Directory.Exists(TempDir))
            {
                return;
            }

            foreach (var dir in Directory.GetDirectories(TempDir, "update-V*"))
            {
                if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddHours(-1))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
        }
        catch
        {
            // Best effort only.
        }
    }

    /// <summary>
    /// Starts a PowerShell that shows 「正在更新」, waits for this process to end, backs up the
    /// files the package replaces, copies <paramref name="folder"/> over the program folder
    /// (retrying while files are locked) and leaves the outcome in <see cref="OutcomePath"/>.
    /// When a file cannot be copied the backup is put back so the old version still runs. With
    /// <paramref name="restart"/> the program is started again either way. The caller then closes.
    /// </summary>
    public void ApplyAfterExit(string folder, Version version, bool restart)
    {
        var target = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var exe = Environment.ProcessPath ?? Path.Combine(target, Program + ".exe");
        var work = Path.GetDirectoryName(Path.GetDirectoryName(folder)!)!;
        var script = Path.Combine(work, "apply-update.ps1");
        File.WriteAllText(script, BuildScript(Environment.ProcessId, folder, target, exe, work, version, restart), new UTF8Encoding(true));
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = work,
        });
        log($"自動更新：V{version.ToString(3)} 會在程式關閉後套用（重新開啟：{(restart ? "是" : "否")}）。");
    }

    /// <summary>The filled-in update script (also written out by the CI preview tool for a syntax check).</summary>
    internal static string BuildScript(int pid, string source, string target, string exe, string work, Version version, bool restart)
    {
        static string Quote(string s) => "'" + s.Replace("'", "''") + "'";
        return ApplyScript
            .Replace("@PID@", pid.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("@SOURCE@", Quote(source))
            .Replace("@TARGET@", Quote(target))
            .Replace("@EXE@", Quote(exe))
            .Replace("@WORK@", Quote(work))
            .Replace("@OUTCOME@", Quote(OutcomePath))
            .Replace("@PROGRAM@", Quote(Program))
            .Replace("@VERSION@", Quote(version.ToString(3)))
            .Replace("@RESTART@", restart ? "$true" : "$false")
            .Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    /// <summary>The script <see cref="ApplyAfterExit"/> runs; @NAME@ are filled in, quoted.</summary>
    private const string ApplyScript = """
        $ErrorActionPreference = 'Stop'
        $pidToWait = @PID@
        $source = @SOURCE@
        $target = @TARGET@
        $exe = @EXE@
        $work = @WORK@
        $outcome = @OUTCOME@
        $program = @PROGRAM@
        $version = @VERSION@
        $restart = @RESTART@
        $form = $null
        function Pump { if ($form) { [System.Windows.Forms.Application]::DoEvents() } }
        function Say([string]$text) { if ($form) { $label.Text = $text; Pump } }
        function WaitMs([int]$ms) { $until = (Get-Date).AddMilliseconds($ms); while ((Get-Date) -lt $until) { Pump; Start-Sleep -Milliseconds 40 } }
        function Retry([scriptblock]$action, [int]$times) {
          for ($i = 1; $i -le $times; $i++) { try { & $action; return } catch { if ($i -eq $times) { throw }; WaitMs 1000 } }
        }
        function RelativeOf([string]$full) { return $full.Substring($source.Length).TrimStart([char]92) }
        try {
          Add-Type -AssemblyName System.Windows.Forms, System.Drawing
          [System.Windows.Forms.Application]::EnableVisualStyles()
          $form = New-Object System.Windows.Forms.Form
          $form.Text = "$program 更新"
          $form.FormBorderStyle = 'FixedDialog'; $form.ControlBox = $false; $form.TopMost = $true
          $form.StartPosition = 'CenterScreen'; $form.ShowInTaskbar = $true
          $form.ClientSize = New-Object System.Drawing.Size(440, 130)
          $form.Font = New-Object System.Drawing.Font('Microsoft JhengHei UI', 10)
          $form.BackColor = [System.Drawing.Color]::FromArgb(244, 246, 248)
          $label = New-Object System.Windows.Forms.Label
          $label.SetBounds(22, 18, 396, 50)
          $bar = New-Object System.Windows.Forms.ProgressBar
          $bar.SetBounds(22, 80, 396, 18); $bar.Style = 'Marquee'; $bar.MarqueeAnimationSpeed = 30
          $form.Controls.AddRange(@($label, $bar))
          $label.Text = "正在更新 $program 到 V$version，請稍候…`n請不要關機或開啟本程式。"
          $form.Show(); $form.Activate(); Pump
        } catch { $form = $null }

        $ok = $false; $detail = ''
        try {
          $process = Get-Process -Id $pidToWait -ErrorAction SilentlyContinue
          $deadline = (Get-Date).AddSeconds(120)
          while ($process -and -not $process.HasExited -and (Get-Date) -lt $deadline) { Pump; Start-Sleep -Milliseconds 40 }
          $files = @(Get-ChildItem -LiteralPath $source -Recurse -File)
          $backup = Join-Path $work 'backup'
          $saved = New-Object System.Collections.Generic.List[string]
          foreach ($file in $files) {
            $relative = RelativeOf $file.FullName
            $current = Join-Path $target $relative
            if (Test-Path -LiteralPath $current -PathType Leaf) {
              $copy = Join-Path $backup $relative
              New-Item -ItemType Directory -Force -Path (Split-Path $copy) | Out-Null
              Retry { Copy-Item -LiteralPath $current -Destination $copy -Force } 10
              $saved.Add($relative)
            }
            Pump
          }
          if ($form) { $bar.Style = 'Continuous'; $bar.Maximum = [Math]::Max(1, $files.Count); $bar.Value = 0 }
          try {
            $n = 0
            foreach ($file in $files) {
              $relative = RelativeOf $file.FullName
              $destination = Join-Path $target $relative
              New-Item -ItemType Directory -Force -Path (Split-Path $destination) | Out-Null
              Retry { Copy-Item -LiteralPath $file.FullName -Destination $destination -Force } 30
              $n++; if ($form) { $bar.Value = $n }; Pump
            }
            $ok = $true
          } catch {
            $detail = "複製失敗：$($_.Exception.Message)"
            Say "更新失敗，正在還原原本的版本…"
            try {
              foreach ($relative in $saved) { Retry { Copy-Item -LiteralPath (Join-Path $backup $relative) -Destination (Join-Path $target $relative) -Force } 10 }
              $detail += "；已還原原本的版本"
            } catch { $detail += "；還原也失敗：$($_.Exception.Message)" }
          }
        } catch {
          if (-not $detail) { $detail = "更新前準備失敗：$($_.Exception.Message)" }
        }
        try {
          New-Item -ItemType Directory -Force -Path (Split-Path $outcome) | Out-Null
          Set-Content -LiteralPath $outcome -Value @($(if ($ok) { 'ok' } else { 'failed' }), $version, $detail) -Encoding UTF8
        } catch { }
        if ($ok) { Say "更新完成，正在開啟 $program V$version…"; WaitMs 1200 }
        else { Say "更新失敗，正在開啟原本的版本…`n可能需要手動更新。"; WaitMs 3000 }
        if ($restart) { try { Start-Process -FilePath $exe -WorkingDirectory $target } catch { } }
        if ($form) { $form.Close() }
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
        """;
}
