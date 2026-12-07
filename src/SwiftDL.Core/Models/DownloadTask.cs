using SwiftDL.Core.Safety;

namespace SwiftDL.Core.Models;

/// <summary>单个下载任务。字段由下载管理器在后台线程更新，界面层负责跨线程调度。</summary>
public sealed class DownloadTask
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string Url { get; init; } = string.Empty;

    /// <summary>最终保存路径。HLS/DASH 任务会在识别媒体类型后改名为 .ts/.mp4。</summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>下载中的临时文件（xxx.ext.swiftdl），完成后原子改名到 FilePath。</summary>
    public string PartPath { get; set; } = string.Empty;

    /// <summary>浏览器嗅探时透传的请求头（Cookie/Referer 等），手动任务为 null。</summary>
    public IReadOnlyDictionary<string, string>? RequestHeaders { get; init; }

    public DownloadStatus Status { get; set; } = DownloadStatus.Queued;

    /// <summary>文件总长度，-1 表示服务器未返回 Content-Length。</summary>
    public long TotalBytes { get; set; } = -1;

    public long DownloadedBytes { get; set; }

    public double SpeedBytesPerSecond { get; set; }

    public string? ErrorMessage { get; set; }

    /// <summary>资源校验信息，续传时用 If-Range 判断资源是否已变化。</summary>
    public string? ETag { get; set; }

    public string? LastModified { get; set; }

    /// <summary>服务器是否支持 Range 分段下载。</summary>
    public bool SupportsRange { get; set; }

    /// <summary>当前任务使用的连接数（0 表示尚未探测）。</summary>
    public int ConnectionCount { get; set; }

    /// <summary>BT 任务完成后是否正在做种（仅运行时状态，不持久化）。</summary>
    public bool IsSeeding { get; set; }

    /// <summary>安装包捆绑软件体检结果：入队时按链接判断，下载完成后再按文件补充（不持久化）。</summary>
    public InstallerRiskReport? Risk { get; set; }

    /// <summary>队列优先级，数值越小越先下载：1 高、3 普通、5 低。</summary>
    public int Priority { get; set; } = DownloadTask.NormalPriority;

    /// <summary>本任务单独使用的连接数，0 表示跟随全局设置。</summary>
    public int ConnectionLimit { get; set; }

    /// <summary>磁力/BT 任务，界面上归到「种子」分类。</summary>
    public bool IsTorrent { get; init; }

    public const int HighPriority = 1;

    public const int NormalPriority = 3;

    public const int LowPriority = 5;

    public DateTime CreatedAt { get; init; } = DateTime.Now;

    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public string FileName => Path.GetFileName(FilePath);

    public double Progress => TotalBytes > 0
        ? Math.Clamp((double)DownloadedBytes / TotalBytes, 0, 1)
        : 0;
}
