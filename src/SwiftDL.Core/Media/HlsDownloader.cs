using System.Collections.Concurrent;
using SwiftDL.Core.Models;

namespace SwiftDL.Core.Media;

/// <summary>
/// HLS 下载：解析主/媒体播放列表，并发抓取分片，按顺序拼接为 .ts（或 fMP4 的 .mp4）。
/// 直播播放列表（无 EXT-X-ENDLIST）与 DRM 加密暂不支持。
/// </summary>
internal sealed class HlsDownloader
{
    private readonly HttpClient _http;
    private readonly AppSettings _settings;
    private readonly ConcurrentDictionary<string, byte[]> _keyCache = new(StringComparer.Ordinal);

    public HlsDownloader(HttpClient http, AppSettings settings)
    {
        _http = http;
        _settings = settings;
    }

    public async Task DownloadAsync(
        DownloadTask task,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var playlistUri = new Uri(task.Url);
        var playlistText = await MediaHttp.GetStringAsync(_http, playlistUri, task.RequestHeaders, cancellationToken);

        var mediaBaseUri = playlistUri;
        if (HlsPlaylistParser.IsMasterPlaylist(playlistText))
        {
            var master = HlsPlaylistParser.ParseMaster(playlistText, playlistUri);
            if (master.HasSeparateAudio)
            {
                throw new NotSupportedException("暂不支持 HLS 独立音轨（EXT-X-MEDIA TYPE=AUDIO），合并音轨需要 ffmpeg");
            }

            var variant = master.Variants
                .OrderByDescending(item => item.Bandwidth)
                .FirstOrDefault()
                ?? throw new InvalidDataException("HLS 主播放列表中没有可用的码率变体");

            mediaBaseUri = variant.Uri;
            playlistText = await MediaHttp.GetStringAsync(_http, mediaBaseUri, task.RequestHeaders, cancellationToken);
        }

        var playlist = HlsPlaylistParser.ParseMedia(playlistText, mediaBaseUri);
        if (!playlist.EndList)
        {
            throw new InvalidOperationException("暂不支持直播 HLS 流（播放列表缺少 EXT-X-ENDLIST）");
        }

        if (playlist.Segments.Count == 0)
        {
            throw new InvalidDataException("HLS 媒体播放列表中没有分片");
        }

        var extension = playlist.MapUri is null ? ".ts" : ".mp4";
        task.FilePath = Path.ChangeExtension(task.FilePath, extension);
        task.PartPath = task.FilePath + ".swiftdl";
        task.SupportsRange = false;
        task.TotalBytes = -1;
        task.DownloadedBytes = 0;

        var connections = Math.Clamp(
            Math.Min(_settings.ConnectionsPerTask, playlist.Segments.Count),
            1,
            AppSettings.ConnectionLimit);
        task.ConnectionCount = connections;

        var partsDirectory = task.PartPath + ".parts";
        TryDeleteDirectory(partsDirectory);
        Directory.CreateDirectory(partsDirectory);

        var parts = new string[playlist.Segments.Count];
        var totalBytes = 0L;

        try
        {
            if (playlist.MapUri is not null)
            {
                var initPath = Path.Combine(partsDirectory, "init.part");
                var initBytes = await MediaHttp.DownloadToFileAsync(
                    _http,
                    playlist.MapUri,
                    initPath,
                    task.RequestHeaders,
                    byteOffset: null,
                    byteLength: null,
                    aesKey: null,
                    iv: null,
                    cancellationToken);

                await AddBytesAsync(initBytes);
                parts = new string[playlist.Segments.Count + 1];
                parts[0] = initPath;

                await DownloadSegmentsAsync(offset: 1);
            }
            else
            {
                await DownloadSegmentsAsync(offset: 0);
            }

            await MediaHttp.ConcatAsync(parts, task.PartPath, cancellationToken);
            task.DownloadedBytes = totalBytes;
            progress?.Report(new DownloadProgress(task.Id, totalBytes, -1));
        }
        catch
        {
            TryDeleteDirectory(partsDirectory);
            TryDeleteFile(task.PartPath);
            task.DownloadedBytes = 0;
            throw;
        }
        finally
        {
            TryDeleteDirectory(partsDirectory);
        }

        async Task DownloadSegmentsAsync(int offset)
        {
            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = connections,
                CancellationToken = cancellationToken
            };

            await Parallel.ForEachAsync(
                Enumerable.Range(0, playlist.Segments.Count),
                options,
                async (index, token) =>
                {
                    var segment = playlist.Segments[index];
                    var path = Path.Combine(partsDirectory, $"{index:D6}.part");

                    byte[]? key = null;
                    byte[]? iv = null;
                    if (segment.Key?.Uri is not null)
                    {
                        key = await GetKeyAsync(segment.Key.Uri, task.RequestHeaders, token);
                        iv = segment.Key.Iv ?? MediaHttp.IvFromSequence(segment.Sequence);
                    }

                    var written = await MediaHttp.DownloadToFileAsync(
                        _http,
                        segment.Uri,
                        path,
                        task.RequestHeaders,
                        segment.ByteOffset,
                        segment.ByteLength,
                        key,
                        iv,
                        token);

                    parts[index + offset] = path;
                    await AddBytesAsync(written);
                });
        }

        Task AddBytesAsync(long bytes)
        {
            var total = Interlocked.Add(ref totalBytes, bytes);
            task.DownloadedBytes = total;
            progress?.Report(new DownloadProgress(task.Id, total, -1));
            return Task.CompletedTask;
        }
    }

    private async Task<byte[]> GetKeyAsync(
        Uri keyUri,
        IReadOnlyDictionary<string, string>? headers,
        CancellationToken cancellationToken)
    {
        var cacheKey = keyUri.ToString();
        if (_keyCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, keyUri);
        if (headers is not null)
        {
            foreach (var (name, value) in headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var key = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (key.Length != 16)
        {
            throw new InvalidDataException($"HLS AES-128 密钥长度异常：{key.Length} 字节");
        }

        _keyCache[cacheKey] = key;
        return key;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // 文件仍被占用时留给系统清理。
        }
    }

    private static void TryDeleteFile(string path)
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
            // 同上。
        }
    }
}
