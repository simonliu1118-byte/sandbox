using System.Diagnostics;

namespace GDriveDownloader;

internal enum QueueStatus
{
    Pending,
    Analyzing,
    Downloading,
    Merging,
    Completed,
    Failed,
    Cancelled,
}

internal sealed class QueueItem
{
    public QueueItem(string url, string? fileId, string? title)
    {
        Url = url;
        FileId = fileId;
        Title = title ?? url;
    }

    public string Url { get; }

    public string? FileId { get; }

    public string Title { get; set; }

    public string? Quality { get; set; }

    public QueueStatus Status { get; set; } = QueueStatus.Pending;

    public string? ErrorMessage { get; set; }

    public string? OutputPath { get; set; }

    public long OutputBytes { get; set; }

    public Stopwatch Elapsed { get; } = new();

    public StreamProgress Video { get; set; }

    public StreamProgress Audio { get; set; }

    public bool HasAudio { get; set; } = true;

    public double? MergeFraction { get; set; }

    public CancellationTokenSource? Cts { get; set; }

    /// <summary>Remove the row once the running download has wound down.</summary>
    public bool RemoveWhenStopped { get; set; }

    public bool IsActive => Status is QueueStatus.Analyzing or QueueStatus.Downloading or QueueStatus.Merging;

    public TaskRow? Row { get; set; }

    public void ResetForRun()
    {
        Status = QueueStatus.Pending;
        ErrorMessage = null;
        OutputPath = null;
        Video = default;
        Audio = default;
        HasAudio = true;
        MergeFraction = null;
        Elapsed.Reset();
    }
}
