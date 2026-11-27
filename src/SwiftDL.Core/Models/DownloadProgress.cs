namespace SwiftDL.Core.Models;

/// <summary>下载进度快照。TotalBytes 为 -1 表示长度未知。</summary>
public sealed record DownloadProgress(string TaskId, long ReceivedBytes, long TotalBytes);
