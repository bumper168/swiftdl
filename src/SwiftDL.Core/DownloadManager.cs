using System.Collections.Concurrent;
using System.Diagnostics;
using MonoTorrent;
using SwiftDL.Core.Models;
using SwiftDL.Core.Safety;
using SwiftDL.Core.Scheduling;
using SwiftDL.Core.Storage;

namespace SwiftDL.Core;

/// <summary>
/// 任务调度与生命周期管理：全局并发受限、暂停/恢复/取消、状态持久化与启动恢复。
/// </summary>
public sealed class DownloadManager : IDisposable
{
    private readonly IDownloadService _downloadService;
    private readonly DownloadStore _store;
    private readonly AppSettings _settings;

    private readonly ConcurrentDictionary<string, DownloadTask> _tasks = new();
    private readonly ConcurrentDictionary<string, byte> _reservedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _runningCts = new();
    private readonly ConcurrentDictionary<string, Task> _runningTasks = new();
    private readonly ConcurrentDictionary<string, byte> _pauseRequests = new();
    private readonly ConcurrentDictionary<string, byte> _cancelRequests = new();
    private readonly ConcurrentDictionary<string, byte> _riskNotified = new();
    private readonly List<DownloadTask> _pending = new();
    private readonly object _gate = new();
    private readonly SemaphoreSlim _signal = new(0);

    /// <summary>同一块磁盘上的并发写入限制：机械盘 / U 盘一次只下一个，避免磁头来回跳。</summary>
    private readonly VolumeGate _volumes = new();

    private readonly object _slotGate = new();
    private int _active;
    private int _maxConcurrent;
    private TaskCompletionSource? _slotAvailable;
    private bool _stopped;

    public DownloadManager(IDownloadService downloadService, DownloadStore store, AppSettings settings)
    {
        _downloadService = downloadService;
        _store = store;
        _settings = settings;
        _maxConcurrent = Math.Max(1, settings.MaxConcurrentTasks);

        if (downloadService is DownloadDispatcher dispatcher)
        {
            dispatcher.SeedingChanged += OnSeedingChanged;
        }

        Restore();
    }

    private void OnSeedingChanged(object? sender, DownloadTask task) => RaiseChanged(task);

    public AppSettings Settings => _settings;

    public string DefaultSaveDirectory => _settings.SaveDirectory;

    public event EventHandler<DownloadTask>? TaskAdded;

    public event EventHandler<DownloadTask>? TaskChanged;

    /// <summary>任务从列表删除后触发，供界面移除对应行。</summary>
    public event EventHandler<DownloadTask>? TaskRemoved;

    /// <summary>下载完成后发现安装包有捆绑软件风险时触发（每个任务只触发一次）。</summary>
    public event EventHandler<DownloadTask>? InstallerRiskDetected;

    public IReadOnlyList<DownloadTask> Tasks =>
        _tasks.Values.OrderByDescending(task => task.CreatedAt).ToList();

    /// <summary>创建任务并加入队列，立即返回。</summary>
    public DownloadTask Enqueue(
        string url,
        string? fileName = null,
        IReadOnlyDictionary<string, string>? requestHeaders = null,
        int priority = DownloadTask.NormalPriority,
        int connectionLimit = 0)
    {
        var isTorrent = TorrentDownloadService.IsTorrentUrl(url.Trim());

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != "magnet"))
        {
            throw new ArgumentException("仅支持 http/https/magnet 链接", nameof(url));
        }

        Directory.CreateDirectory(DefaultSaveDirectory);

        var headers = RequestHeaderPolicy.Sanitize(requestHeaders);
        var filePath = isTorrent
            ? BuildTorrentDirectory(DefaultSaveDirectory, fileName, url.Trim())
            : BuildFilePath(DefaultSaveDirectory, fileName, uri);
        var task = new DownloadTask
        {
            Url = isTorrent ? url.Trim() : uri.ToString(),
            FilePath = filePath,
            PartPath = isTorrent ? string.Empty : filePath + ".swiftdl",
            RequestHeaders = headers.Count > 0 ? headers : null,
            IsTorrent = isTorrent,
            Priority = Math.Clamp(priority, DownloadTask.HighPriority, DownloadTask.LowPriority),
            ConnectionLimit = Math.Clamp(connectionLimit, 0, AppSettings.ConnectionLimit)
        };

        // 下载前先按链接判断一次：命中第三方下载站时界面会先提示再开始。
        task.Risk = InstallerAdvisor.AnalyzeUrl(task.Url, isTorrent ? null : Path.GetFileName(filePath));

        _tasks[task.Id] = task;
        Persist(task);
        TaskAdded?.Invoke(this, task);

        Queue(task, notifyAdded: false);
        return task;
    }

    /// <summary>按用户确认的保存位置创建任务（下载确认对话框里改过路径时使用）。</summary>
    public DownloadTask EnqueueAt(
        string url,
        string targetPath,
        IReadOnlyDictionary<string, string>? requestHeaders = null,
        int priority = DownloadTask.NormalPriority,
        int connectionLimit = 0)
    {
        var trimmed = url.Trim();
        var isTorrent = TorrentDownloadService.IsTorrentUrl(trimmed);

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != "magnet"))
        {
            throw new ArgumentException("仅支持 http/https/magnet 链接", nameof(url));
        }

        if (string.IsNullOrWhiteSpace(targetPath))
        {
            throw new ArgumentException("保存位置不能为空", nameof(targetPath));
        }

        var filePath = Path.GetFullPath(targetPath.Trim());
        if (!_reservedPaths.TryAdd(filePath, 0))
        {
            throw new InvalidOperationException("该保存位置已被其他任务使用");
        }

        var directory = isTorrent ? filePath : Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var headers = RequestHeaderPolicy.Sanitize(requestHeaders);
        var task = new DownloadTask
        {
            Url = isTorrent ? trimmed : uri.ToString(),
            FilePath = filePath,
            PartPath = isTorrent ? string.Empty : filePath + ".swiftdl",
            RequestHeaders = headers.Count > 0 ? headers : null,
            IsTorrent = isTorrent,
            Priority = Math.Clamp(priority, DownloadTask.HighPriority, DownloadTask.LowPriority),
            ConnectionLimit = Math.Clamp(connectionLimit, 0, AppSettings.ConnectionLimit)
        };

        task.Risk = InstallerAdvisor.AnalyzeUrl(task.Url, isTorrent ? null : Path.GetFileName(filePath));

        _tasks[task.Id] = task;
        Persist(task);
        TaskAdded?.Invoke(this, task);

        Queue(task, notifyAdded: false);
        return task;
    }

    /// <summary>下载确认对话框的默认保存位置，只做命名不占用路径。</summary>
    public string GetSuggestedPath(string url, string? fileName)
    {
        var trimmed = url.Trim();

        // 本地 .torrent 文件：用种子内部名称作为目录名。
        if (TorrentDownloadService.IsTorrentFile(trimmed))
        {
            try
            {
                return SuggestTorrentDirectory(Torrent.Load(trimmed).Name);
            }
            catch (Exception)
            {
                return SuggestTorrentDirectory(Path.GetFileNameWithoutExtension(trimmed));
            }
        }

        if (TorrentDownloadService.IsTorrentUrl(trimmed))
        {
            var name = fileName;
            if (string.IsNullOrWhiteSpace(name) && MagnetLink.TryParse(trimmed, out var magnet))
            {
                name = magnet.Name;
            }

            return SuggestTorrentDirectory(name);
        }

        var uri = Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed) ? parsed : null;
        var baseName = !string.IsNullOrWhiteSpace(fileName)
            ? Path.GetFileName(fileName.Trim())
            : uri is null ? "download" : Path.GetFileName(uri.LocalPath);
        baseName = SanitizeName(baseName);

        var extension = Path.GetExtension(baseName);
        var stem = Path.GetFileNameWithoutExtension(baseName);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = "download";
            extension = string.Empty;
        }

        var suggested = Path.Combine(DefaultSaveDirectory, stem + extension);
        for (var index = 1; File.Exists(suggested); index++)
        {
            suggested = Path.Combine(DefaultSaveDirectory, $"{stem} ({index}){extension}");
        }

        return suggested;
    }

    private string SuggestTorrentDirectory(string? name)
    {
        name = SanitizeName(string.IsNullOrWhiteSpace(name) ? "torrent" : name);
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "torrent";
        }

        var candidate = Path.Combine(DefaultSaveDirectory, name);
        for (var index = 1; Directory.Exists(candidate) || File.Exists(candidate); index++)
        {
            candidate = Path.Combine(DefaultSaveDirectory, $"{name} ({index})");
        }

        return candidate;
    }

    /// <summary>由本地 .torrent 文件创建任务（资源管理器右键入口）。</summary>
    public DownloadTask EnqueueTorrentFile(string torrentFile, string? targetDirectory = null)
    {
        var fullPath = Path.GetFullPath(torrentFile);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("找不到 torrent 文件", fullPath);
        }

        var torrent = Torrent.Load(fullPath);
        var filePath = string.IsNullOrWhiteSpace(targetDirectory)
            ? BuildTorrentDirectory(DefaultSaveDirectory, torrent.Name, fullPath)
            : ReserveTorrentDirectory(targetDirectory);

        var task = new DownloadTask
        {
            Url = fullPath,
            FilePath = filePath,
            PartPath = string.Empty,
            IsTorrent = true
        };

        _tasks[task.Id] = task;
        Persist(task);
        TaskAdded?.Invoke(this, task);

        Queue(task, notifyAdded: false);
        return task;
    }

    private string ReserveTorrentDirectory(string directory)
    {
        var fullPath = Path.GetFullPath(directory.Trim());
        if (!_reservedPaths.TryAdd(fullPath, 0))
        {
            throw new InvalidOperationException("该保存位置已被其他任务使用");
        }

        Directory.CreateDirectory(fullPath);
        return fullPath;
    }

    /// <summary>
    /// Windows 文件名卫生处理：非法字符、保留设备名（CON/NUL/COM1…）、结尾点与空格、超长名字。
    /// 这些情况不处理会直接抛 PathTooLongException，或者生成一个永远删不掉的空文件。
    /// </summary>
    internal static string SanitizeName(string? name, string fallback = "download")
    {
        var raw = (name ?? string.Empty).Trim();
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            raw = raw.Replace(invalid, '_');
        }

        raw = raw.Trim().TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(raw) || raw is "." or "..")
        {
            raw = fallback;
        }

        var extension = Path.GetExtension(raw);
        var stem = Path.GetFileNameWithoutExtension(raw);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = fallback;
            extension = string.Empty;
        }

        // 保留设备名（CON、NUL、COM1 等）即使带扩展名也不能用，前面加下划线规避。
        if (ReservedNames.Contains(stem))
        {
            stem = "_" + stem;
        }

        const int maxLength = 120;
        if (extension.Length > 24)
        {
            extension = extension[..24];
        }

        var budget = Math.Max(1, maxLength - extension.Length);
        if (stem.Length > budget)
        {
            stem = stem[..budget];
        }

        return stem + extension;
    }

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>后台消费队列，直到应用退出。</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        ResumeInterrupted();

        try
        {
            while (!Volatile.Read(ref _stopped))
            {
                await _signal.WaitAsync(cancellationToken);
                await WaitForSlotAsync(cancellationToken);

                var task = TakeNext();
                if (task is null)
                {
                    ReleaseSlot();

                    // 队列没空但目标盘都排满了：等一会儿再看，别空转占着全局名额。
                    if (HasPending())
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
                        _signal.Release();
                    }

                    continue;
                }

                // 占住这块盘的名额；任务结束（完成/失败/取消）时释放。
                var volumeLease = _volumes.Enter(task.FilePath);

                var runner = Task.Run(() => RunTaskAsync(task, cancellationToken), CancellationToken.None);
                _runningTasks[task.Id] = runner;
                _ = runner.ContinueWith(
                    completed =>
                    {
                        _runningTasks.TryRemove(task.Id, out _);
                        volumeLease?.Dispose();
                        ReleaseSlot();
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException)
        {
            // 应用退出，正常结束。
        }
    }

    /// <summary>暂停：运行中的任务取消当前连接并保留断点，排队中的任务直接置为暂停。</summary>
    public void Pause(string taskId)
    {
        if (!_tasks.TryGetValue(taskId, out var task))
        {
            return;
        }

        lock (_gate)
        {
            if (_pending.Remove(task))
            {
                task.Status = DownloadStatus.Paused;
                task.SpeedBytesPerSecond = 0;
                Persist(task);
                RaiseChanged(task);
                return;
            }
        }

        if (_runningCts.TryGetValue(taskId, out var cts))
        {
            _pauseRequests[taskId] = 0;
            cts.Cancel();
        }
    }

    /// <summary>恢复暂停或失败的任务。</summary>
    public void Resume(string taskId)
    {
        if (!_tasks.TryGetValue(taskId, out var task))
        {
            return;
        }

        if (task.Status is not (DownloadStatus.Paused or DownloadStatus.Failed))
        {
            return;
        }

        task.ErrorMessage = null;
        Queue(task, notifyAdded: false);
        RaiseChanged(task);
    }

    /// <summary>取消：删除临时文件与分段记录。</summary>
    public void Cancel(string taskId)
    {
        if (!_tasks.TryGetValue(taskId, out var task))
        {
            return;
        }

        lock (_gate)
        {
            if (_pending.Remove(task))
            {
                _store.DeleteSegments(task.Id);
                TryDelete(task.PartPath);
                TryDeleteTorrentData(task);
                task.Status = DownloadStatus.Canceled;
                task.SpeedBytesPerSecond = 0;
                task.DownloadedBytes = 0;
                Persist(task);
                RaiseChanged(task);
                return;
            }
        }

        if (_runningCts.TryGetValue(taskId, out var cts))
        {
            _cancelRequests[taskId] = 0;
            cts.Cancel();
        }
    }

    /// <summary>从列表删除任务；运行时先取消，deleteFiles 为 true 时同时删除已下载内容。</summary>
    public void Remove(string taskId, bool deleteFiles)
    {
        if (!_tasks.TryRemove(taskId, out var task))
        {
            return;
        }

        lock (_gate)
        {
            _pending.Remove(task);
        }

        if (_downloadService is DownloadDispatcher dispatcher)
        {
            dispatcher.StopSeeding(taskId);
        }

        if (_runningCts.TryGetValue(taskId, out var cts))
        {
            _cancelRequests[taskId] = 0;
            cts.Cancel();
        }

        _store.DeleteTask(taskId);
        _reservedPaths.TryRemove(task.FilePath, out _);

        if (deleteFiles)
        {
            TryDelete(task.PartPath);
            if (TorrentDownloadService.IsTorrentUrl(task.Url))
            {
                TryDeleteTorrentData(task);
            }
            else
            {
                TryDelete(task.FilePath);
            }
        }

        TaskRemoved?.Invoke(this, task);
    }

    /// <summary>重新下载：清空进度与分段记录后重新入队，已完成任务的旧文件会被覆盖。</summary>
    public void Restart(string taskId)
    {
        if (!_tasks.TryGetValue(taskId, out var task))
        {
            return;
        }

        if (task.Status is DownloadStatus.Downloading or DownloadStatus.Queued)
        {
            return;
        }

        task.ErrorMessage = null;
        task.DownloadedBytes = 0;
        task.TotalBytes = -1;
        task.ConnectionCount = 0;
        task.SpeedBytesPerSecond = 0;
        task.SupportsRange = false;
        task.ETag = null;
        task.LastModified = null;
        task.IsSeeding = false;

        _store.DeleteSegments(task.Id);
        TryDelete(task.PartPath);
        Queue(task, notifyAdded: false);
        RaiseChanged(task);
    }

    /// <summary>退出前暂停全部任务并等待断点落盘。</summary>
    public async Task ShutdownAsync(TimeSpan timeout)
    {
        Volatile.Write(ref _stopped, true);

        lock (_gate)
        {
            foreach (var task in _pending)
            {
                task.Status = DownloadStatus.Paused;
                task.SpeedBytesPerSecond = 0;
                Persist(task);
            }

            _pending.Clear();
        }

        foreach (var (id, cts) in _runningCts)
        {
            _pauseRequests[id] = 0;
            cts.Cancel();
        }

        var running = Task.WhenAll(_runningTasks.Values.ToArray());
        await Task.WhenAny(running, Task.Delay(timeout));
    }

    /// <summary>保存新设置。并发数与连接数对后续启动的任务立即生效。</summary>
    public void ApplySettings(AppSettings updated)
    {
        updated.Normalize();
        _settings.SaveDirectory = updated.SaveDirectory;
        _settings.MaxConcurrentTasks = updated.MaxConcurrentTasks;
        _settings.ConnectionsPerTask = updated.ConnectionsPerTask;
        _settings.AutoResumeOnStartup = updated.AutoResumeOnStartup;
        _settings.SpeedLimitKBps = updated.SpeedLimitKBps;
        _settings.UploadLimitKBps = updated.UploadLimitKBps;
        _settings.SeedAfterDownload = updated.SeedAfterDownload;
        _settings.TrackerAcceleration = updated.TrackerAcceleration;
        _settings.ProxyUrl = updated.ProxyUrl;
        _settings.Theme = updated.Theme;
        _settings.Language = updated.Language;
        _settings.ShutdownWhenDone = updated.ShutdownWhenDone;
        _settings.UpdateCheckEnabled = updated.UpdateCheckEnabled;
        _settings.SkippedVersion = updated.SkippedVersion;
        _settings.WarnBundledSoftware = updated.WarnBundledSoftware;
        _settings.Save();

        if (_downloadService is ISettingsAwareDownloadService aware)
        {
            aware.ApplySettings(_settings);
        }

        SetMaxConcurrent(_settings.MaxConcurrentTasks);
    }

    /// <summary>记录「跳过此版本」，下次不再为这个版本弹更新提示。</summary>
    public void SetSkippedVersion(string version)
    {
        _settings.SkippedVersion = (version ?? string.Empty).Trim();
        _settings.Save();
    }

    public void Dispose()
    {
        foreach (var cts in _runningCts.Values)
        {
            cts.Dispose();
        }

        _store.Dispose();
        _signal.Dispose();
        _volumes.Dispose();
    }

    private async Task RunTaskAsync(DownloadTask task, CancellationToken appToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(appToken);
        _runningCts[task.Id] = linked;

        task.Status = DownloadStatus.Downloading;
        task.ErrorMessage = null;
        task.SpeedBytesPerSecond = 0;
        Persist(task);

        // 立刻通知界面：从这里到第一次进度回调之间还要探测 URL、等服务器响应头，
        // 慢链接上可能要好几秒。不通知的话界面会一直停在「排队中」，看起来像是卡在队列里。
        RaiseChanged(task);

        var lastBytes = task.DownloadedBytes;
        var speedWatch = Stopwatch.StartNew();

        var progress = new SynchronousProgress<DownloadProgress>(snapshot =>
        {
            if (snapshot.ReceivedBytes > task.DownloadedBytes)
            {
                task.DownloadedBytes = snapshot.ReceivedBytes;
            }

            if (snapshot.TotalBytes > 0)
            {
                task.TotalBytes = snapshot.TotalBytes;
            }

            var elapsed = speedWatch.Elapsed.TotalSeconds;
            if (elapsed >= 0.2)
            {
                var instant = (task.DownloadedBytes - lastBytes) / elapsed;
                task.SpeedBytesPerSecond = task.SpeedBytesPerSecond <= 0
                    ? instant
                    : task.SpeedBytesPerSecond * 0.7 + instant * 0.3;
                lastBytes = task.DownloadedBytes;
                speedWatch.Restart();
            }

            RaiseChanged(task);
        });

        try
        {
            await _downloadService.DownloadAsync(task, progress, linked.Token);

            // 校验落盘长度：服务器提前断开时部分下载器会「正常返回」，
            // 如果不校验就会被当成完成，文件静默被截断。总量未知（-1）时跳过。
            VerifyCompletedBytes(task);

            // 未知长度的资源（如 HLS/DASH 媒体流）在完成后用已下载字节数补齐总长度，保证进度显示为 100%。
            if (task.TotalBytes <= 0 && task.DownloadedBytes > 0)
            {
                task.TotalBytes = task.DownloadedBytes;
            }

            task.Status = DownloadStatus.Completed;
            task.ErrorMessage = null;
            if (task.TotalBytes > 0)
            {
                task.DownloadedBytes = task.TotalBytes;
            }

            _store.DeleteSegments(task.Id);

            // 文件落地后再体检一次：数字签名、版本信息、是否夹带常见捆绑软件。
            task.Risk = InstallerAdvisor.Merge(task.Risk, InstallerAdvisor.AnalyzeFile(task.FilePath));
        }
        catch (OperationCanceledException)
        {
            if (_cancelRequests.TryRemove(task.Id, out _))
            {
                _store.DeleteSegments(task.Id);
                TryDelete(task.PartPath);
                TryDeleteTorrentData(task);
                task.DownloadedBytes = 0;
                task.Status = DownloadStatus.Canceled;
            }
            else
            {
                task.Status = DownloadStatus.Paused;
            }
        }
        catch (Exception ex)
        {
            task.Status = DownloadStatus.Failed;
            task.ErrorMessage = ex.Message;
        }
        finally
        {
            task.SpeedBytesPerSecond = 0;
            task.UpdatedAt = DateTime.Now;
            Persist(task);
            _pauseRequests.TryRemove(task.Id, out _);
            _cancelRequests.TryRemove(task.Id, out _);
            _runningCts.TryRemove(task.Id, out _);

            // 完成/失败/暂停的最终状态需要通知界面刷新。
            RaiseChanged(task);

            // 安装包体检出现风险时单独提醒一次（每个任务只提醒一次）。
            if (task.Status == DownloadStatus.Completed &&
                task.Risk is { ShouldWarn: true } &&
                _riskNotified.TryAdd(task.Id, 0))
            {
                InstallerRiskDetected?.Invoke(this, task);
            }
        }
    }

    /// <summary>
    /// 完成后核对实际字节数：分段下载器已自行校验，单连接/未知长度路径全靠这里兜底，
    /// 避免服务器提前断流后仍标记完成、用户拿到半截文件。
    /// </summary>
    private static void VerifyCompletedBytes(DownloadTask task)
    {
        if (task.TotalBytes <= 0)
        {
            return;
        }

        var path = File.Exists(task.PartPath)
            ? task.PartPath
            : File.Exists(task.FilePath) ? task.FilePath : null;
        if (path is null)
        {
            return;
        }

        long length;
        try
        {
            length = new FileInfo(path).Length;
        }
        catch (IOException)
        {
            return;
        }

        if (length < task.TotalBytes)
        {
            throw new IOException(
                $"下载不完整：已落盘 {length} 字节 / 应为 {task.TotalBytes} 字节（服务器提前断开了连接）");
        }
    }

    private void Restore()
    {
        foreach (var task in _store.LoadTasks())
        {
            if (string.IsNullOrWhiteSpace(task.PartPath))
            {
                task.PartPath = task.FilePath + ".swiftdl";
            }

            // 上次异常退出（或正在下载）的任务一律按暂停处理，随后按设置自动恢复。
            if (task.Status is DownloadStatus.Downloading or DownloadStatus.Queued)
            {
                task.Status = DownloadStatus.Paused;
                task.SpeedBytesPerSecond = 0;
                _store.SaveTask(task);
            }

            _tasks[task.Id] = task;
            _reservedPaths[task.FilePath] = 0;
        }

        _store.TrimHistory();
    }

    private void ResumeInterrupted()
    {
        if (!_settings.AutoResumeOnStartup)
        {
            return;
        }

        var paused = _tasks.Values
            .Where(task => task.Status == DownloadStatus.Paused)
            .OrderBy(task => task.CreatedAt)
            .ToList();

        foreach (var task in paused)
        {
            Queue(task, notifyAdded: false);
        }
    }

    private void Queue(DownloadTask task, bool notifyAdded)
    {
        if (Volatile.Read(ref _stopped))
        {
            return;
        }

        task.Status = DownloadStatus.Queued;

        lock (_gate)
        {
            if (!_pending.Contains(task))
            {
                _pending.Add(task);
            }
        }

        Persist(task);
        if (notifyAdded)
        {
            TaskAdded?.Invoke(this, task);
        }

        _signal.Release();
    }

    /// <summary>调整队列优先级（1 高 / 3 普通 / 5 低），排队中的任务会立即按新优先级取用。</summary>
    public void SetPriority(string taskId, int priority)
    {
        if (!_tasks.TryGetValue(taskId, out var task))
        {
            return;
        }

        task.Priority = Math.Clamp(priority, DownloadTask.HighPriority, DownloadTask.LowPriority);
        Persist(task);
        RaiseChanged(task);

        // 打散的排队顺序需要重新按优先级取任务，唤醒调度循环。
        if (task.Status == DownloadStatus.Queued)
        {
            _signal.Release();
        }
    }

    /// <summary>设置单个任务的连接数（0 表示跟随全局设置）。只对之后重新开始下载的任务生效。</summary>
    public void SetConnectionLimit(string taskId, int limit)
    {
        if (!_tasks.TryGetValue(taskId, out var task))
        {
            return;
        }

        task.ConnectionLimit = Math.Clamp(limit, 0, AppSettings.ConnectionLimit);
        Persist(task);
        RaiseChanged(task);
    }

    private DownloadTask? TakeNext()
    {
        lock (_gate)
        {
            if (_pending.Count == 0)
            {
                return null;
            }

            DownloadTask? task = null;
            foreach (var candidate in _pending)
            {
                // 目标盘的名额已经用完：跳过它，让别的盘上的任务先走，
                // 免得一个塞满的盘把整条队列堵住。
                if (!_volumes.HasCapacity(candidate.FilePath))
                {
                    continue;
                }

                // 优先级数值小的先下；同优先级保持创建顺序。
                if (task is null || candidate.Priority < task.Priority)
                {
                    task = candidate;
                }
            }

            if (task is null)
            {
                return null;
            }

            _pending.Remove(task);
            return task;
        }
    }

    /// <summary>队列里还有没有任务（用于区分「队列空了」和「盘都排满了」）。</summary>
    private bool HasPending()
    {
        lock (_gate)
        {
            return _pending.Count > 0;
        }
    }

    private async Task WaitForSlotAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task? wait = null;

            lock (_slotGate)
            {
                if (_active < _maxConcurrent)
                {
                    _active++;
                    return;
                }

                _slotAvailable ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                wait = _slotAvailable.Task;
            }

            await wait.WaitAsync(cancellationToken);
        }
    }

    private void ReleaseSlot()
    {
        lock (_slotGate)
        {
            if (_active > 0)
            {
                _active--;
            }

            var pending = _slotAvailable;
            _slotAvailable = null;
            pending?.TrySetResult();
        }
    }

    private void SetMaxConcurrent(int value)
    {
        lock (_slotGate)
        {
            _maxConcurrent = Math.Max(1, value);
            var pending = _slotAvailable;
            _slotAvailable = null;
            pending?.TrySetResult();
        }
    }

    private string BuildFilePath(string directory, string? fileName, Uri uri)
    {
        var rawName = string.IsNullOrWhiteSpace(fileName)
            ? Path.GetFileName(uri.LocalPath)
            : Path.GetFileName(fileName.Trim());

        var name = SanitizeName(rawName);
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);

        var candidate = Path.Combine(directory, name);
        var index = 1;
        while (File.Exists(candidate) || !_reservedPaths.TryAdd(candidate, 0))
        {
            candidate = Path.Combine(directory, $"{stem} ({index++}){extension}");
        }

        return candidate;
    }

    /// <summary>磁力任务的保存目录：优先用 dn 参数命名，取不到时用 info hash 前 8 位。</summary>
    private string BuildTorrentDirectory(string directory, string? fileName, string url)
    {
        var name = fileName;

        if (string.IsNullOrWhiteSpace(name) && MagnetLink.TryParse(url, out var magnet))
        {
            name = magnet.Name;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            var hashIndex = url.IndexOf("btih:", StringComparison.OrdinalIgnoreCase);
            var hash = hashIndex >= 0 ? url[(hashIndex + 5)..] : string.Empty;
            var end = hash.IndexOfAny(['&', '?', '#']);
            if (end >= 0)
            {
                hash = hash[..end];
            }

            name = hash.Length >= 8 ? "torrent-" + hash[..8] : "torrent";
        }

        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        name = SanitizeName(name, "torrent");
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "torrent";
        }

        var candidate = Path.Combine(directory, name);
        var index = 1;
        while (Directory.Exists(candidate) || File.Exists(candidate) || !_reservedPaths.TryAdd(candidate, 0))
        {
            candidate = Path.Combine(directory, $"{name} ({index++})");
        }

        return candidate;
    }

    /// <summary>取消磁力任务时删除下载目录与元数据缓存。</summary>
    private static void TryDeleteTorrentData(DownloadTask task)
    {
        if (!TorrentDownloadService.IsTorrentUrl(task.Url))
        {
            return;
        }

        try
        {
            if (Directory.Exists(task.FilePath))
            {
                Directory.Delete(task.FilePath, recursive: true);
            }
        }
        catch (IOException)
        {
            // 文件仍被占用时忽略，用户可稍后手动删除。
        }
        catch (UnauthorizedAccessException)
        {
        }

        try
        {
            var metadata = TorrentDownloadService.GetMetadataPath(task.Id);
            if (File.Exists(metadata))
            {
                File.Delete(metadata);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private void Persist(DownloadTask task)
    {
        // 任务已从列表删除时不再写回数据库，避免删除后重启又被恢复。
        if (!_tasks.ContainsKey(task.Id))
        {
            return;
        }

        task.UpdatedAt = DateTime.Now;
        _store.SaveTask(task);
    }

    private void RaiseChanged(DownloadTask task) => TaskChanged?.Invoke(this, task);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 文件被占用时忽略，后续启动可再次清理。
        }
    }

    /// <summary>同步回调的 IProgress，避免 Progress&lt;T&gt; 切换线程带来的时序问题。</summary>
    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
