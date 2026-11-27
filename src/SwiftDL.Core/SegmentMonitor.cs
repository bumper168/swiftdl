using System.Collections.Concurrent;

namespace SwiftDL.Core;

/// <summary>某个分段在界面上的实时快照（字节偏移 + 已写入量）。</summary>
public sealed record SegmentSnapshot(int Index, long Start, long End, long Done, bool Active)
{
    public long Length => End - Start + 1;

    public double Progress => Length <= 0 ? 0 : Math.Clamp((double)Done / Length, 0, 1);
}

/// <summary>
/// 分段下载的实时快照登记处：下载服务把任务的分段读数注册进来，界面按需轮询。
/// 只保存委托，不持有任务对象，任务结束后注销，不占内存。
/// </summary>
public static class SegmentMonitor
{
    private static readonly ConcurrentDictionary<string, Func<IReadOnlyList<SegmentSnapshot>>> Sources = new();

    public static void Register(string taskId, Func<IReadOnlyList<SegmentSnapshot>> source) =>
        Sources[taskId] = source;

    public static void Unregister(string taskId) => Sources.TryRemove(taskId, out _);

    /// <summary>任务不在分段下载中（未开始 / 已完成 / 不支持 Range）时返回 null。</summary>
    public static IReadOnlyList<SegmentSnapshot>? TrySnapshot(string taskId) =>
        Sources.TryGetValue(taskId, out var source) ? source() : null;
}
