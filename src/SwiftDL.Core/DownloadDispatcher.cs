using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Core;

/// <summary>按链接协议把任务分发给 HTTP 或 BT 下载器。</summary>
public sealed class DownloadDispatcher : IDownloadService, ISettingsAwareDownloadService, IDisposable
{
    private readonly HttpDownloadService _http;
    private readonly TorrentDownloadService _torrent;

    public DownloadDispatcher(AppSettings settings, DownloadStore store)
    {
        _http = new HttpDownloadService(settings, store);
        _torrent = new TorrentDownloadService(settings);
        _torrent.SeedingChanged += OnSeedingChanged;
    }

    /// <summary>BT 做种状态变化时转发，供界面刷新。</summary>
    public event EventHandler<DownloadTask>? SeedingChanged;

    private void OnSeedingChanged(object? sender, DownloadTask task) => SeedingChanged?.Invoke(this, task);

    public Task DownloadAsync(
        DownloadTask task,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken) =>
        TorrentDownloadService.IsTorrentUrl(task.Url)
            ? _torrent.DownloadAsync(task, progress, cancellationToken)
            : _http.DownloadAsync(task, progress, cancellationToken);

    public void ApplySettings(AppSettings settings)
    {
        _http.ApplySettings(settings);
        _torrent.ApplySettings(settings);
    }

    /// <summary>停止指定磁力任务的做种（删除任务时调用）。</summary>
    public void StopSeeding(string taskId) => _torrent.StopSeeding(taskId);

    public void Dispose() => _torrent.Dispose();
}
