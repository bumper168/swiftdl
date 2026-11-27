using SwiftDL.Core.Models;

namespace SwiftDL.Core;

/// <summary>下载执行器抽象，P1 将新增多线程分段实现。</summary>
public interface IDownloadService
{
    Task DownloadAsync(DownloadTask task, IProgress<DownloadProgress>? progress, CancellationToken cancellationToken);
}
