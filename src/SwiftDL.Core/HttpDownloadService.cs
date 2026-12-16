using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Win32.SafeHandles;
using SwiftDL.Core.Media;
using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Core;

/// <summary>
/// P1 下载器：先探测服务器是否支持 Range，再按连接数切成多个分段并发下载。
/// 不支持 Range、长度未知或文件过小时自动回退单连接；所有请求都会透传嗅探到的请求头。
/// </summary>
public sealed class HttpDownloadService : IDownloadService, ISettingsAwareDownloadService
{
    private const int BufferSize = 131072;
    /// <summary>开启限速时改用更小的读块，让速度曲线更平滑（避免一次读 128KB 等半秒）。</summary>
    private const int ThrottledBufferSize = 32768;
    private const long SingleConnectionThreshold = 2L * 1024 * 1024;
    private const long MinChunkSize = 1L * 1024 * 1024;
    private const long MaxChunkSize = 16L * 1024 * 1024;
    private const int MaxRetries = 3;
    private const int ReportIntervalMs = 200;
    private const int SaveIntervalMs = 2000;
    private const long MinSplitRemaining = 1L * 1024 * 1024;

    /// <summary>等服务器响应头的上限。超时即放弃，避免任务长期卡在连接中占用磁盘名额。</summary>
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(60);

    /// <summary>当前应使用的读块大小：限速时用小读块，不限速时用大读块减少系统调用。</summary>
    private int CurrentBufferSize => _settings.SpeedLimitKBps > 0 ? ThrottledBufferSize : BufferSize;

    private readonly AppSettings _settings;
    private readonly DownloadStore _store;
    private readonly SpeedLimiter _limiter;
    private readonly object _clientGate = new();
    private HttpClient _http;
    private string _proxyUrl;

    public HttpDownloadService(AppSettings settings, DownloadStore store)
    {
        _settings = settings;
        _store = store;
        _limiter = new SpeedLimiter(Math.Max(0, settings.SpeedLimitKBps) * 1024L);
        _proxyUrl = settings.ProxyUrl ?? string.Empty;
        _http = CreateClient(_proxyUrl);
    }

    /// <summary>按当前代理设置重建 HttpClient；连接池上限按「并发任务 × 单任务连接数」计算。</summary>
    private HttpClient CreateClient(string proxyUrl)
    {
        var handler = new SocketsHttpHandler
        {
            // 多个任务并发时共用连接池，上限必须覆盖最坏情况，否则高并发设置会互相排队。
            MaxConnectionsPerServer = Math.Max(
                64,
                Math.Max(1, _settings.MaxConcurrentTasks) * AppSettings.ConnectionLimit),
            // HTTP/2 支持多路复用；同时允许额外连接，避免单个连接成为瓶颈。
            EnableMultipleHttp2Connections = true,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };

        if (!string.IsNullOrWhiteSpace(proxyUrl))
        {
            // 显式代理：http://host:port 或 socks5://host:port
            handler.UseProxy = true;
            handler.Proxy = new WebProxy(proxyUrl);
        }

        return new HttpClient(new ThrottleHandler(handler, _limiter))
        {
            // 大文件下载可能持续很久，超时交由 CancellationToken 控制。
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    /// <summary>立即应用全局限速与代理设置（0 表示不限速，代理为空表示跟随系统）。</summary>
    public void ApplySettings(AppSettings settings)
    {
        _limiter.BytesPerSecond = Math.Max(0, settings.SpeedLimitKBps) * 1024L;

        var proxy = settings.ProxyUrl ?? string.Empty;
        lock (_clientGate)
        {
            if (!string.Equals(proxy, _proxyUrl, StringComparison.OrdinalIgnoreCase))
            {
                _proxyUrl = proxy;
                _http = CreateClient(proxy);
            }
        }
    }

    public async Task DownloadAsync(DownloadTask task, IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(task.PartPath))
        {
            task.PartPath = task.FilePath + ".swiftdl";
        }

        var directory = Path.GetDirectoryName(task.FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // 优先按 URL 后缀识别 HLS/DASH，无法判断时再通过探测响应头识别。
        var mediaKind = MediaDetector.FromUrl(task.Url);
        if (mediaKind == MediaKind.Progressive)
        {
            mediaKind = await ProbeAsync(task, cancellationToken);
        }
        else
        {
            PrepareMediaTask(task);
        }

        if (mediaKind == MediaKind.Hls)
        {
            await new HlsDownloader(_http, _settings).DownloadAsync(task, progress, cancellationToken);
            MoveToFinalPath(task);
            return;
        }

        if (mediaKind == MediaKind.Dash)
        {
            await new DashDownloader(_http, _settings).DownloadAsync(task, progress, cancellationToken);
            MoveToFinalPath(task);
            return;
        }

        var rangeEligible = task.SupportsRange && task.TotalBytes > 0 && task.TotalBytes >= SingleConnectionThreshold;

        try
        {
            if (!rangeEligible)
            {
                await DownloadSingleAsync(task, progress, cancellationToken);
                return;
            }

            await DownloadSegmentedAsync(task, progress, cancellationToken);
        }
        catch (RangeNotSupportedException)
        {
            // 下载途中资源发生变化（If-Range 不匹配返回 200），清空断点后整任务重下一次。
            task.ETag = null;
            task.LastModified = null;
            task.TotalBytes = -1;
            task.DownloadedBytes = 0;
            _store.DeleteSegments(task.Id);
            TryDelete(task.PartPath);

            await ProbeAsync(task, cancellationToken);
            if (!task.SupportsRange || task.TotalBytes <= 0 || task.TotalBytes < SingleConnectionThreshold)
            {
                await DownloadSingleAsync(task, progress, cancellationToken);
                return;
            }

            await DownloadSegmentedAsync(task, progress, cancellationToken);
        }

        MoveToFinalPath(task);
    }

    #region 探测

    private async Task<MediaKind> ProbeAsync(DownloadTask task, CancellationToken cancellationToken)
    {
        // 等响应头必须有上限：否则遇到只握手、不回数据的服务器，任务会无限卡在
        // 「连接中」，同时一直占着所在磁盘的并发名额，后面新加的任务就会永远排队。
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probeCts.CancelAfter(ProbeTimeout);

        using var request = new HttpRequestMessage(HttpMethod.Get, task.Url);
        ApplyHeaders(request, task.RequestHeaders);
        request.Headers.Range = new RangeHeaderValue(0, 0);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, probeCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException($"服务器 {ProbeTimeout.TotalSeconds:0} 秒内没有响应，已放弃本次连接。");
        }

        using var probeResponse = response;

        // 签名 URL 可能没有 .m3u8/.mpd 后缀，需要靠 Content-Type 识别。
        var mediaKind = MediaDetector.FromContentType(response.Content.Headers.ContentType?.MediaType);
        if (mediaKind != MediaKind.Progressive)
        {
            PrepareMediaTask(task);
            return mediaKind;
        }

        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            var total = response.Content.Headers.ContentRange?.Length ?? -1;
            ApplyProbeResult(task, total, supportsRange: true, response);
            return MediaKind.Progressive;
        }

        if (response.StatusCode == HttpStatusCode.OK)
        {
            var total = response.Content.Headers.ContentLength ?? -1;
            ApplyProbeResult(task, total, supportsRange: false, response);
            return MediaKind.Progressive;
        }

        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            // 空文件或异常 Range 响应，按不支持分段处理。
            ApplyProbeResult(task, 0, supportsRange: true, response);
            return MediaKind.Progressive;
        }

        response.EnsureSuccessStatusCode();
        return MediaKind.Progressive;
    }

    private void PrepareMediaTask(DownloadTask task)
    {
        // 媒体流没有稳定的字节总长度，也不保留分片断点，恢复时重新拉取播放列表。
        task.SupportsRange = false;
        task.TotalBytes = -1;
        task.DownloadedBytes = 0;
        task.ETag = null;
        task.LastModified = null;
        _store.DeleteSegments(task.Id);
        TryDelete(task.PartPath);
    }

    private void ApplyProbeResult(DownloadTask task, long total, bool supportsRange, HttpResponseMessage response)
    {
        var etag = response.Headers.ETag?.ToString();
        var lastModified = response.Content.Headers.LastModified?.ToString("R");

        // 资源长度或 ETag 变化说明文件已被替换，之前的断点数据不可用。
        var changed = task.TotalBytes > 0 && total > 0 && task.TotalBytes != total;
        if (!changed && task.ETag is not null && etag is not null && !string.Equals(task.ETag, etag, StringComparison.Ordinal))
        {
            changed = true;
        }

        task.SupportsRange = supportsRange;
        task.ETag = etag ?? task.ETag;
        task.LastModified = lastModified ?? task.LastModified;
        task.TotalBytes = total;

        if (changed || !supportsRange)
        {
            task.DownloadedBytes = 0;
            _store.DeleteSegments(task.Id);
        }
    }

    #endregion

    #region 分段下载

    private async Task DownloadSegmentedAsync(DownloadTask task, IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        var total = task.TotalBytes;
        // 任务自己指定了连接数就优先用它（对标 MDM 的单任务连接数设置），否则跟随全局设置。
        var requested = task.ConnectionLimit > 0 ? task.ConnectionLimit : _settings.ConnectionsPerTask;
        var connections = Math.Clamp(requested, 1, AppSettings.ConnectionLimit);
        task.ConnectionCount = connections;

        var segments = PrepareSegments(task, total, connections);
        var state = new DownloadState(task, segments, connections);

        // 先确认磁盘剩余空间够不够：分段下载会一次性预分配到完整长度，
        // 不预检的话会在磁盘写满后才报一个看不懂的 IO 错误。
        EnsureFreeSpace(task.PartPath, total);

        // 把分段的实时读数挂在登记处，界面「连接明细」窗口按需轮询。
        SegmentMonitor.Register(task.Id, () => state.SnapshotForMonitor());

        using var reporterCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var reporter = ReportLoopAsync(state, progress, reporterCts.Token);

        var handle = File.OpenHandle(task.PartPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, FileOptions.Asynchronous);
        try
        {
            RandomAccess.SetLength(handle, total);

            var workers = new Task[connections];
            for (var i = 0; i < connections; i++)
            {
                var workerIndex = i;
                workers[i] = Task.Run(() => WorkerLoopAsync(state, workerIndex, handle, cancellationToken), CancellationToken.None);
            }

            await Task.WhenAll(workers);
        }
        finally
        {
            await reporterCts.CancelAsync();
            try
            {
                await reporter;
            }
            catch (OperationCanceledException)
            {
                // 上报循环随任务取消正常结束。
            }

            task.DownloadedBytes = state.TotalDone();
            _store.SaveSegments(state.Snapshot());
            SegmentMonitor.Unregister(task.Id);

            try
            {
                handle.Dispose();
            }
            catch (Exception)
            {
                // 句柄关闭失败不影响后续状态记录。
            }
        }

        if (task.DownloadedBytes < total)
        {
            throw new IOException($"分段下载未完成（{task.DownloadedBytes}/{total}）");
        }

        progress?.Report(new DownloadProgress(task.Id, total, total));
    }

    /// <summary>下载前检查目标磁盘剩余空间，避免写到一半才因为磁盘满失败。</summary>
    private static void EnsureFreeSpace(string path, long totalBytes)
    {
        if (totalBytes <= 0)
        {
            return;
        }

        try
        {
            var existing = File.Exists(path) ? new FileInfo(path).Length : 0;
            var needed = Math.Max(0, totalBytes - existing);

            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root))
            {
                return;
            }

            var drive = new DriveInfo(root);
            if (!drive.IsReady)
            {
                return;
            }

            if (drive.AvailableFreeSpace < needed)
            {
                throw new IOException(
                    $"磁盘空间不足：还需 {FormatSize(needed)}，{drive.Name} 只剩 {FormatSize(drive.AvailableFreeSpace)}");
            }
        }
        catch (ArgumentException)
        {
            // 路径不是本地磁盘（例如 UNC 或虚拟盘），跳过检查。
        }
        catch (IOException)
        {
            throw;
        }
        catch (Exception)
        {
            // 查询磁盘信息失败时不阻断下载。
        }
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1024L * 1024 * 1024
            ? $"{bytes / 1024d / 1024 / 1024:0.0} GB"
            : $"{bytes / 1024d / 1024:0.0} MB";

    private List<DownloadSegment> PrepareSegments(DownloadTask task, long total, int connections)
    {
        var existing = _store.LoadSegments(task.Id);
        if (existing.Count > 0)
        {
            var covered = existing.Sum(segment => segment.Length);
            var firstStart = existing.Min(segment => segment.Start);
            var lastEnd = existing.Max(segment => segment.End);
            if (covered == total && firstStart == 0 && lastEnd == total - 1)
            {
                task.DownloadedBytes = existing.Sum(segment => segment.DoneBytes);
                return existing.ToList();
            }

            // 记录与当前文件总长度对不上（切块方案变了 / 上次记录不完整）时不能直接用，
            // 但已下载的区域要保留：按新切块重建，再把已完成的部分标记为已完成，避免整段重下。
            var resumed = PlanSegments(task.Id, total, connections);
            MarkDonePrefixes(resumed, existing);
            _store.ReplaceSegments(task.Id, resumed);
            task.DownloadedBytes = resumed.Sum(segment => Math.Min(Volatile.Read(ref segment.DoneBytes), segment.Length));
            return resumed;
        }

        var planned = PlanSegments(task.Id, total, connections);
        _store.ReplaceSegments(task.Id, planned);
        task.DownloadedBytes = 0;
        return planned;
    }

    /// <summary>把旧分段的已下载前缀映射到新切块上，新分段起点落在旧已完成区域内的就跳过对应字节。</summary>
    private static void MarkDonePrefixes(List<DownloadSegment> planned, IReadOnlyList<DownloadSegment> existing)
    {
        foreach (var segment in planned)
        {
            foreach (var old in existing)
            {
                var done = Volatile.Read(ref old.DoneBytes);
                if (done <= 0)
                {
                    continue;
                }

                var doneEnd = old.Start + Math.Min(done, old.Length) - 1;
                if (segment.Start < old.Start || segment.Start > doneEnd)
                {
                    continue;
                }

                var marked = Math.Min(doneEnd, segment.End) - segment.Start + 1;
                if (marked > 0)
                {
                    Interlocked.Exchange(ref segment.DoneBytes, marked);
                }

                break;
            }
        }
    }

    internal static List<DownloadSegment> PlanSegments(string taskId, long total, int connections)
    {
        var chunk = Math.Clamp(total / (connections * 4L), MinChunkSize, MaxChunkSize);
        var segments = new List<DownloadSegment>();
        var index = 0;

        for (long start = 0; start < total;)
        {
            var end = Math.Min(start + chunk - 1, total - 1);
            segments.Add(new DownloadSegment
            {
                TaskId = taskId,
                Index = index++,
                Start = start,
                End = end
            });
            start = end + 1;
        }

        return segments;
    }

    private async Task WorkerLoopAsync(DownloadState state, int workerIndex, SafeFileHandle handle, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 触发限速后逐步减少活跃连接数。
            if (workerIndex >= state.Budget)
            {
                return;
            }

            var work = state.TakeNext();
            if (work is null)
            {
                // 没有未开始的分段了：从一个仍在下载的分段尾部抢一半过来，避免连接空转。
                work = state.TryStealForIdle();
                if (work is null)
                {
                    return;
                }
            }

            try
            {
                await DownloadSegmentAsync(state, work, handle, cancellationToken);
            }
            finally
            {
                state.Release(work);
            }

            state.TrySplitSlowSegment();
        }
    }

    private async Task DownloadSegmentAsync(DownloadState state, SegmentWork work, SafeFileHandle handle, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await StreamSegmentAsync(state, work, handle, cancellationToken);
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (RangeNotSupportedException)
            {
                throw;
            }
            catch (Exception) when (attempt < MaxRetries)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500 * (1 << attempt)), cancellationToken);
            }
        }
    }

    private async Task StreamSegmentAsync(DownloadState state, SegmentWork work, SafeFileHandle handle, CancellationToken cancellationToken)
    {
        var segment = work.Segment;

        while (Volatile.Read(ref segment.DoneBytes) < segment.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var from = segment.NextOffset;
            if (from > segment.End)
            {
                return;
            }

            using var request = BuildRangeRequest(state.Task, from, segment.End);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                // 资源已被截断或分段越界，视为该段完成，交给最终校验。
                SetDone(segment);
                return;
            }

            if (response.StatusCode == HttpStatusCode.OK)
            {
                throw new RangeNotSupportedException();
            }

            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                state.Throttle();
                throw new HttpRequestException($"服务器限流：{(int)response.StatusCode}");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            var contentRange = response.Content.Headers.ContentRange;
            if (contentRange?.From is long actualFrom && actualFrom != from)
            {
                throw new RangeNotSupportedException();
            }

            var readInRequest = 0L;
            var bufferSize = CurrentBufferSize;
            var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);

                try
                {
                    while (true)
                    {
                        var current = Volatile.Read(ref segment.DoneBytes);
                        var remaining = segment.Length - current;
                        if (remaining <= 0)
                        {
                            break;
                        }

                        var maxRead = (int)Math.Min(bufferSize, remaining);
                        var read = await stream.ReadAsync(buffer.AsMemory(0, maxRead), cancellationToken);
                        if (read <= 0)
                        {
                            break;
                        }

                        var offset = segment.Start + current;
                        await RandomAccess.WriteAsync(handle, buffer.AsMemory(0, read), offset, cancellationToken);

                        Interlocked.Add(ref segment.DoneBytes, read);
                        work.OnBytes(read);
                        state.AddBytes(read);
                        readInRequest += read;
                    }
                }
                catch (IOException) when (!cancellationToken.IsCancellationRequested)
                {
                    // 服务器提前断开连接（百度网盘等对单次请求限长的站点常见）：
                    // 已经落盘的字节仍然有效，下面从断点重新发 Range 请求接着拉。
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            if (readInRequest == 0 && Volatile.Read(ref segment.DoneBytes) < segment.Length)
            {
                throw new IOException("连接提前结束");
            }
        }
    }

    private HttpRequestMessage BuildRangeRequest(DownloadTask task, long from, long to)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, task.Url)
        {
            // 支持 HTTP/2 的站点上，多条分段可以复用同一连接，省掉重复握手。
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        ApplyHeaders(request, task.RequestHeaders);
        request.Headers.Range = new RangeHeaderValue(from, to);

        var validator = task.ETag;
        if (validator is not null && validator.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
        {
            // 弱 ETag 不适合 If-Range，改用 Last-Modified。
            validator = task.LastModified;
        }

        if (!string.IsNullOrEmpty(validator))
        {
            request.Headers.TryAddWithoutValidation("If-Range", validator);
        }

        return request;
    }

    private async Task ReportLoopAsync(DownloadState state, IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        var saveWatch = Stopwatch.StartNew();
        try
        {
            while (true)
            {
                await Task.Delay(ReportIntervalMs, cancellationToken);

                var done = state.TotalDone();
                state.Task.DownloadedBytes = done;
                progress?.Report(new DownloadProgress(state.Task.Id, done, state.Task.TotalBytes));

                if (saveWatch.ElapsedMilliseconds >= SaveIntervalMs)
                {
                    _store.SaveSegments(state.Snapshot());
                    saveWatch.Restart();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常结束。
        }
    }

    private static void SetDone(DownloadSegment segment) =>
        Interlocked.Exchange(ref segment.DoneBytes, segment.Length);

    #endregion

    #region 单连接回退

    private async Task DownloadSingleAsync(DownloadTask task, IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        task.ConnectionCount = 1;

        using var request = new HttpRequestMessage(HttpMethod.Get, task.Url)
        {
            // 单连接下载优先使用 HTTP/2（服务器不支持时自动回退到 1.1），可明显提升大文件吞吐。
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        ApplyHeaders(request, task.RequestHeaders);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? task.TotalBytes;
        if (total > 0)
        {
            task.TotalBytes = total;
        }

        task.DownloadedBytes = 0;
        progress?.Report(new DownloadProgress(task.Id, 0, task.TotalBytes));

        var reportWatch = Stopwatch.StartNew();
        long received = 0;
        var bufferSize = CurrentBufferSize;

        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var target = new FileStream(
                task.PartPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
            try
            {
                while (true)
                {
                    var read = await source.ReadAsync(buffer.AsMemory(0, bufferSize), cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    received += read;
                    task.DownloadedBytes = received;

                    if (reportWatch.ElapsedMilliseconds >= ReportIntervalMs)
                    {
                        progress?.Report(new DownloadProgress(task.Id, received, task.TotalBytes));
                        reportWatch.Restart();
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        catch (OperationCanceledException)
        {
            // 单连接无法续传，暂停时丢弃临时文件，下次从 0 开始。
            task.DownloadedBytes = 0;
            TryDelete(task.PartPath);
            throw;
        }

        progress?.Report(new DownloadProgress(task.Id, received, task.TotalBytes));

        // 单连接路径下服务器提前断开时 ReadAsync 只会返回 0，不会抛异常；
        // 这里必须自己核对长度，否则半截文件会被当成成功下载。
        if (task.TotalBytes > 0 && received < task.TotalBytes)
        {
            throw new IOException($"连接被服务器提前断开：已收 {received} 字节 / 应为 {task.TotalBytes} 字节");
        }

        MoveToFinalPath(task);
    }

    #endregion

    /// <summary>
    /// 把临时文件改名成最终文件。目标位置已有同名文件且是「本任务开始之前就存在的」（用户自己的文件、
    /// 别的任务的结果）时改名为 xxx (1).ext，不覆盖别人；只有本任务之前失败重试留下的旧文件才允许覆盖。
    /// </summary>
    private void MoveToFinalPath(DownloadTask task)
    {
        if (!File.Exists(task.PartPath))
        {
            return;
        }

        if (File.Exists(task.FilePath))
        {
            var existing = new FileInfo(task.FilePath);
            var producedByThisTask = existing.LastWriteTime >= task.CreatedAt.AddSeconds(-2);
            if (!producedByThisTask)
            {
                task.FilePath = FindFreePath(task.FilePath);
            }
        }

        File.Move(task.PartPath, task.FilePath, overwrite: true);
    }

    private static string FindFreePath(string path)
    {
        var directory = Path.GetDirectoryName(path);
        var stem = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);

        if (string.IsNullOrEmpty(directory))
        {
            return path;
        }

        for (var index = 1; index < 1000; index++)
        {
            var candidate = Path.Combine(directory, $"{stem} ({index}){extension}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, $"{stem} ({Guid.NewGuid():N}){extension}");
    }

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
            // 文件被占用时留给下次启动清理。
        }
    }

    /// <summary>应用嗅探透传的请求头；未携带 UA 时使用默认标识。</summary>
    private static void ApplyHeaders(HttpRequestMessage request, IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is not null)
        {
            foreach (var (name, value) in headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        if (!request.Headers.Contains("User-Agent"))
        {
            request.Headers.TryAddWithoutValidation("User-Agent", RequestHeaderPolicy.DefaultUserAgent);
        }
    }

    private sealed class RangeNotSupportedException : Exception
    {
    }

    /// <summary>分段下载的共享状态：工作列表、连接预算、速度统计。</summary>
    private sealed class DownloadState
    {
        private readonly object _gate = new();
        private readonly List<SegmentWork> _works;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private long _totalBytes;
        private int _budget;
        private int _nextIndex;

        public DownloadState(DownloadTask task, List<DownloadSegment> segments, int connections)
        {
            Task = task;
            Segments = segments;
            _budget = connections;
            _nextIndex = segments.Count;
            _works = segments.Select(segment => new SegmentWork(segment)).ToList();
        }

        public DownloadTask Task { get; }

        public List<DownloadSegment> Segments { get; }

        public int Budget => Volatile.Read(ref _budget);

        public void AddBytes(int read) => Interlocked.Add(ref _totalBytes, read);

        public long TotalDone()
        {
            lock (_gate)
            {
                return Segments.Sum(segment => Math.Min(Volatile.Read(ref segment.DoneBytes), segment.Length));
            }
        }

        /// <summary>在锁内复制分段列表，避免持久化时与动态二分并发修改冲突。</summary>
        public List<DownloadSegment> Snapshot()
        {
            lock (_gate)
            {
                return Segments.ToList();
            }
        }

        /// <summary>供界面「连接明细」轮询的分段快照，带「是否有人在下载」标记。</summary>
        public List<SegmentSnapshot> SnapshotForMonitor()
        {
            lock (_gate)
            {
                var owned = new HashSet<DownloadSegment>(_works.Where(work => work.Owned).Select(work => work.Segment));
                return Segments
                    .OrderBy(segment => segment.Start)
                    .Select(segment => new SegmentSnapshot(
                        segment.Index,
                        segment.Start,
                        segment.End,
                        Math.Min(Volatile.Read(ref segment.DoneBytes), segment.Length),
                        owned.Contains(segment)))
                    .ToList();
            }
        }

        /// <summary>
        /// 空闲连接窃取：从一个仍在下载、剩余量最大的分段尾部切一半出来给空闲连接。
        /// MDM/IDM 的「动态重分配」就是这个意思——先跑完的连接去分担别人没下完的部分。
        /// </summary>
        public SegmentWork? TryStealForIdle()
        {
            lock (_gate)
            {
                if (_budget <= 1 || _works.Count == 0)
                {
                    return null;
                }

                SegmentWork? candidate = null;
                var bestRemaining = 0L;
                foreach (var work in _works)
                {
                    if (!work.Owned)
                    {
                        continue;
                    }

                    var remaining = work.Segment.Length - Volatile.Read(ref work.Segment.DoneBytes);
                    if (remaining < MinSplitRemaining)
                    {
                        continue;
                    }

                    if (remaining > bestRemaining)
                    {
                        bestRemaining = remaining;
                        candidate = work;
                    }
                }

                if (candidate is null)
                {
                    return null;
                }

                var done = Volatile.Read(ref candidate.Segment.DoneBytes);
                var splitOffset = candidate.Segment.Start + done + bestRemaining / 2;
                if (splitOffset <= candidate.Segment.NextOffset || splitOffset > candidate.Segment.End)
                {
                    return null;
                }

                var newSegment = new DownloadSegment
                {
                    TaskId = candidate.Segment.TaskId,
                    Index = _nextIndex++,
                    Start = splitOffset,
                    End = candidate.Segment.End
                };

                candidate.Segment.End = splitOffset - 1;
                Segments.Add(newSegment);

                var newWork = new SegmentWork(newSegment) { Owned = true };
                newWork.SampleWatch.Restart();
                _works.Add(newWork);
                return newWork;
            }
        }

        public double AverageSpeed => _totalBytes / Math.Max(_watch.Elapsed.TotalSeconds, 0.001);

        public SegmentWork? TakeNext()
        {
            lock (_gate)
            {
                foreach (var work in _works)
                {
                    if (!work.Owned && !work.Segment.IsCompleted)
                    {
                        work.Owned = true;
                        work.SampleWatch.Restart();
                        return work;
                    }
                }

                return null;
            }
        }

        public void Release(SegmentWork work)
        {
            lock (_gate)
            {
                work.Owned = false;
            }
        }

        public void Throttle()
        {
            var current = Volatile.Read(ref _budget);
            if (current > 2)
            {
                Volatile.Write(ref _budget, Math.Max(2, current / 2));
            }
        }

        /// <summary>空闲连接窃取剩余量最大且速度明显偏低的分段的后半段。</summary>
        public void TrySplitSlowSegment()
        {
            var average = AverageSpeed;
            if (average <= 0)
            {
                return;
            }

            lock (_gate)
            {
                if (_budget <= 1)
                {
                    return;
                }

                SegmentWork? candidate = null;
                foreach (var work in _works)
                {
                    if (!work.Owned || work.Speed <= 0)
                    {
                        continue;
                    }

                    var remaining = work.Segment.Length - Volatile.Read(ref work.Segment.DoneBytes);
                    if (remaining < MinSplitRemaining || work.Speed >= average * 0.7)
                    {
                        continue;
                    }

                    if (candidate is null ||
                        work.Segment.Length - Volatile.Read(ref work.Segment.DoneBytes) >
                        candidate.Segment.Length - Volatile.Read(ref candidate.Segment.DoneBytes))
                    {
                        candidate = work;
                    }
                }

                if (candidate is null)
                {
                    return;
                }

                var done = Volatile.Read(ref candidate.Segment.DoneBytes);
                var remainingBytes = candidate.Segment.Length - done;
                var splitOffset = candidate.Segment.Start + done + remainingBytes / 2;
                if (splitOffset <= candidate.Segment.NextOffset || splitOffset > candidate.Segment.End)
                {
                    return;
                }

                var newSegment = new DownloadSegment
                {
                    TaskId = candidate.Segment.TaskId,
                    Index = _nextIndex++,
                    Start = splitOffset,
                    End = candidate.Segment.End
                };

                candidate.Segment.End = splitOffset - 1;
                Segments.Add(newSegment);
                _works.Add(new SegmentWork(newSegment));
            }
        }
    }

    private sealed class SegmentWork
    {
        private readonly object _gate = new();

        public SegmentWork(DownloadSegment segment) => Segment = segment;

        public DownloadSegment Segment { get; }

        public bool Owned { get; set; }

        public double Speed { get; private set; }

        private long _sampleBytes;

        public Stopwatch SampleWatch { get; } = new();

        public void OnBytes(int read)
        {
            lock (_gate)
            {
                _sampleBytes += read;
                var elapsed = SampleWatch.Elapsed.TotalSeconds;
                if (elapsed >= 0.5)
                {
                    Speed = _sampleBytes / elapsed;
                    _sampleBytes = 0;
                    SampleWatch.Restart();
                }
            }
        }
    }
}
