namespace SwiftDL.Core.Models;

/// <summary>下载任务状态。</summary>
public enum DownloadStatus
{
    Queued,
    Downloading,
    Paused,
    Completed,
    Failed,
    Canceled
}
