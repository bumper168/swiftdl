using System.Collections.Concurrent;
using System.IO;
using MonoTorrent;
using MonoTorrent.Client;
using SwiftDL.Core.Models;

namespace SwiftDL.Core;

/// <summary>
/// BT/磁力下载：基于 MonoTorrent（MIT）共享一个客户端引擎，任务级暂停/恢复通过取消令牌实现。
/// torrent 的数据保存在任务专属目录（DownloadTask.FilePath），磁力元数据缓存在 %APPDATA%\SwiftDL\torrents。
/// </summary>
public sealed class TorrentDownloadService : IDownloadService, ISettingsAwareDownloadService
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);

    private readonly AppSettings _settings;
    private readonly object _engineGate = new();
    private readonly ConcurrentDictionary<string, SeedingEntry> _seeders = new();
    private ClientEngine? _engine;
    private bool _disposed;

    public TorrentDownloadService(AppSettings settings) => _settings = settings;

    /// <summary>做种状态变化（开始/停止做种）时触发，供界面刷新。</summary>
    public event EventHandler<DownloadTask>? SeedingChanged;

    /// <summary>磁力元数据（.torrent）缓存路径，恢复任务时优先使用。</summary>
    public static string GetMetadataPath(string taskId) =>
        Path.Combine(AppSettings.DataDirectory, "torrents", taskId + ".torrent");

    public static bool IsTorrentUrl(string url) =>
        url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) || IsTorrentFile(url);

    /// <summary>本地 .torrent 文件（与以 .torrent 结尾的 http 链接区分）。</summary>
    public static bool IsTorrentFile(string value) =>
        !value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
        !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
        value.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase);

    public async Task DownloadAsync(
        DownloadTask task,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(task.FilePath);

        var engine = GetEngine();
        var manager = await AddAsync(engine, task, cancellationToken);

        // 开启做种后任务完成时保留在引擎中继续上传，直到应用退出。
        var keepSeeding = false;

        try
        {
            if (!manager.HasMetadata)
            {
                await manager.WaitForMetadataAsync(cancellationToken);
            }

            SaveMetadata(task, manager);
            await manager.StartAsync().WaitAsync(cancellationToken);
            await PumpProgressAsync(task, manager, progress, cancellationToken);

            keepSeeding = _settings.SeedAfterDownload;
        }
        finally
        {
            if (!keepSeeding)
            {
                await StopAndRemoveAsync(engine, manager);
            }
        }

        if (keepSeeding)
        {
            task.IsSeeding = true;
            _seeders[task.Id] = new SeedingEntry(engine, manager, task);
            SeedingChanged?.Invoke(this, task);
        }
    }

    /// <summary>停止所有正在做种的任务（关闭做种开关时调用）。</summary>
    public void StopAllSeeding()
    {
        foreach (var taskId in _seeders.Keys)
        {
            StopSeeding(taskId);
        }
    }

    /// <summary>停止指定任务的做种（删除任务或关闭开关时调用）。</summary>
    public void StopSeeding(string taskId)
    {
        if (!_seeders.TryRemove(taskId, out var entry))
        {
            return;
        }

        entry.Task.IsSeeding = false;
        SeedingChanged?.Invoke(this, entry.Task);
        _ = StopAndRemoveAsync(entry.Engine, entry.Manager);
    }

    /// <summary>立即应用全局限速与做种设置（做种设置对新添加的种子生效）。</summary>
    public void ApplySettings(AppSettings settings)
    {
        if (!settings.SeedAfterDownload)
        {
            StopAllSeeding();
        }

        ClientEngine? engine;
        lock (_engineGate)
        {
            engine = _engine;
        }

        if (engine is not null)
        {
            _ = UpdateEngineSettingsAsync(engine);
        }
    }

    private async Task UpdateEngineSettingsAsync(ClientEngine engine)
    {
        try
        {
            await engine.UpdateSettingsAsync(BuildEngineSettings());
        }
        catch (Exception)
        {
            // 引擎正在停止时忽略，下次启动会按新设置创建。
        }
    }

    private static async Task StopAndRemoveAsync(ClientEngine engine, TorrentManager manager)
    {
        try
        {
            await manager.StopAsync(StopTimeout);
        }
        catch (Exception)
        {
            // 停止失败不覆盖原始错误；引擎退出时会统一清理。
        }

        try
        {
            // 保留已下载数据，恢复时重新校验后可继续。
            await engine.RemoveAsync(manager, RemoveMode.KeepAllData);
        }
        catch (Exception)
        {
            // 引擎已释放或任务已被移除时忽略。
        }
    }

    public void Dispose()
    {
        // 先逐个停止做种，再停引擎，避免退出时仍有任务在对外上传。
        StopAllSeeding();

        ClientEngine? engine;
        lock (_engineGate)
        {
            _disposed = true;
            engine = _engine;
            _engine = null;
        }

        if (engine is null)
        {
            return;
        }

        try
        {
            engine.StopAllAsync(StopTimeout).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // 退出阶段忽略引擎停止异常。
        }

        engine.Dispose();
    }

    private async Task<TorrentManager> AddAsync(
        ClientEngine engine,
        DownloadTask task,
        CancellationToken cancellationToken)
    {
        var settings = new TorrentSettingsBuilder
        {
            AllowDht = true,
            AllowPeerExchange = true,
            // 下载完成后是否做种由是否保留 TorrentManager 控制，不启用初始做种模式。
            AllowInitialSeeding = false,
            CreateContainingDirectory = true
        }.ToSettings();

        var metadataPath = GetMetadataPath(task.Id);
        TorrentManager manager;
        if (File.Exists(metadataPath))
        {
            var torrent = Torrent.Load(metadataPath);
            manager = await engine.AddAsync(torrent, task.FilePath, settings).WaitAsync(cancellationToken);
        }
        else if (IsTorrentFile(task.Url))
        {
            // 资源管理器右键提交的本地种子文件。
            var torrent = Torrent.Load(task.Url);
            manager = await engine.AddAsync(torrent, task.FilePath, settings).WaitAsync(cancellationToken);
        }
        else
        {
            var magnet = MagnetLink.Parse(task.Url);
            manager = await engine.AddAsync(magnet, task.FilePath, settings).WaitAsync(cancellationToken);
        }

        await AddPublicTrackersAsync(manager, cancellationToken);
        return manager;
    }

    /// <summary>
    /// 为种子补充公共 Tracker，增加 peer 发现渠道（本地实现的「Tracker 加速」）。
    /// 私有种子按规范不允许额外 Tracker，会直接跳过。
    /// </summary>
    private async Task AddPublicTrackersAsync(TorrentManager manager, CancellationToken cancellationToken)
    {
        if (!_settings.TrackerAcceleration || manager.Torrent?.IsPrivate == true)
        {
            return;
        }

        foreach (var tracker in PublicTrackers.Defaults)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await manager.TrackerManager.AddTrackerAsync(tracker);
            }
            catch (Exception)
            {
                // 单个 Tracker 不可用时跳过，不影响下载本身。
            }
        }
    }

    private static async Task PumpProgressAsync(
        DownloadTask task,
        TorrentManager manager,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var total = manager.Torrent?.Size ?? task.TotalBytes;
            var completed = total > 0
                ? (long)(total * Math.Clamp(manager.Progress, 0, 1))
                : manager.Monitor.DataBytesReceived;

            task.TotalBytes = total;
            task.ConnectionCount = manager.OpenConnections;
            task.SpeedBytesPerSecond = manager.Monitor.DownloadRate;
            progress?.Report(new DownloadProgress(task.Id, completed, total));

            if (manager.Complete)
            {
                progress?.Report(new DownloadProgress(task.Id, total, total));
                return;
            }

            if (manager.State == TorrentState.Error)
            {
                throw new InvalidOperationException($"BT 下载失败：{manager.Error}");
            }

            if (manager.State is TorrentState.Stopped or TorrentState.Stopping)
            {
                throw new InvalidOperationException("BT 下载已停止（可能没有可用种子）");
            }

            await Task.Delay(ProgressInterval, cancellationToken);
        }
    }

    private static void SaveMetadata(DownloadTask task, TorrentManager manager)
    {
        try
        {
            var source = manager.MetadataPath;
            if (string.IsNullOrEmpty(source) || !File.Exists(source))
            {
                return;
            }

            var target = GetMetadataPath(task.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
        }
        catch (Exception)
        {
            // 元数据缓存失败不影响下载本身，恢复时会重新获取。
        }
    }

    private ClientEngine GetEngine()
    {
        lock (_engineGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            _engine ??= CreateEngine();
            return _engine;
        }
    }

    private ClientEngine CreateEngine() => new(BuildEngineSettings());

    private EngineSettings BuildEngineSettings()
    {
        var cacheDirectory = Path.Combine(AppSettings.DataDirectory, "torrents");
        Directory.CreateDirectory(cacheDirectory);

        var limitBytesPerSecond = Math.Max(0, _settings.SpeedLimitKBps) * 1024;
        var uploadLimitBytesPerSecond = Math.Max(0, _settings.UploadLimitKBps) * 1024;

        return new EngineSettingsBuilder
        {
            CacheDirectory = cacheDirectory,
            AllowPortForwarding = false,
            AllowLocalPeerDiscovery = false,
            // 单任务连接数提高后，全局上限同步放宽，并加快半开连接的握手节奏以更快找到 peer。
            MaximumConnections = Math.Clamp(_settings.ConnectionsPerTask * 25, 100, 500),
            MaximumHalfOpenConnections = 50,
            MaximumDownloadRate = limitBytesPerSecond,
            MaximumUploadRate = uploadLimitBytesPerSecond
        }.ToSettings();
    }

    private sealed record SeedingEntry(ClientEngine Engine, TorrentManager Manager, DownloadTask Task);
}
