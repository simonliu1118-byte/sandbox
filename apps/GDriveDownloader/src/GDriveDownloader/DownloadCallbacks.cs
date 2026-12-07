namespace GDriveDownloader;

internal readonly record struct StreamProgress(long Bytes, long? Total, double BytesPerSecond)
{
    public double? Fraction => Total is > 0 ? Math.Clamp((double)Bytes / Total.Value, 0, 1) : null;
}

internal enum DownloadPhase
{
    Analyzing,
    Downloading,
    Merging,
}

/// <summary>What the engine reports back while one queue item runs.</summary>
internal sealed class DownloadCallbacks
{
    public required Action<string> Log { get; init; }

    public Action<string>? Title { get; init; }

    public Action<DownloadPhase>? Phase { get; init; }

    public Action<string>? Quality { get; init; }

    public Action<StreamProgress>? VideoProgress { get; init; }

    public Action<StreamProgress>? AudioProgress { get; init; }

    public Action<bool>? AudioAvailable { get; init; }

    public Action<double?>? MergeProgress { get; init; }
}
