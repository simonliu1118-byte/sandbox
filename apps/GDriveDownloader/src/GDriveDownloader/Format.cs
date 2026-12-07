namespace GDriveDownloader;

internal static class Format
{
    public static string Bytes(long bytes)
    {
        var mb = bytes / 1024.0 / 1024.0;
        return mb >= 1024 ? $"{mb / 1024:0.00} GB" : mb >= 1 ? $"{mb:0.0} MB" : $"{bytes / 1024.0:0} KB";
    }

    public static string Speed(double bytesPerSecond)
    {
        var kb = bytesPerSecond / 1024;
        return kb >= 1024 ? $"{kb / 1024:0.0} MB/s" : $"{kb:0} KB/s";
    }

    public static string Duration(TimeSpan span)
    {
        if (span.TotalHours >= 1)
        {
            return $"{(int)span.TotalHours} 小時 {span.Minutes} 分";
        }

        return span.TotalMinutes >= 1 ? $"{(int)span.TotalMinutes} 分 {span.Seconds} 秒" : $"{Math.Max(1, (int)Math.Round(span.TotalSeconds))} 秒";
    }
}
