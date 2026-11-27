namespace SwiftDL.Core.Models;

/// <summary>任务的一个分段。[Start, End] 均为文件内的闭区间字节偏移。</summary>
public sealed class DownloadSegment
{
    public required string TaskId { get; init; }

    public required int Index { get; set; }

    public required long Start { get; init; }

    private long _end;

    /// <summary>分段结束偏移（闭区间）。动态二分时会被缩小，工作线程会并发读取，因此用原子访问。</summary>
    public long End
    {
        get => Volatile.Read(ref _end);
        set => Interlocked.Exchange(ref _end, value);
    }

    /// <summary>该分段已写入的字节数。下载线程用 Interlocked 更新，因此保留为字段。</summary>
    public long DoneBytes;

    public long Length => End - Start + 1;

    public bool IsCompleted => DoneBytes >= Length;

    /// <summary>下一次请求的起始偏移（续传位置）。</summary>
    public long NextOffset => Start + DoneBytes;
}
