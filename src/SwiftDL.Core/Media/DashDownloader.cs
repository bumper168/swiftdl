using System.Diagnostics;
using SwiftDL.Core.Models;

namespace SwiftDL.Core.Media;

/// <summary>
/// DASH 下载：解析 MPD，抓取带宽最高的视频/音频轨道分片并拼接为 fMP4。
/// 音视频分离时需要本机 ffmpeg（LGPL 构建）完成无损合并。
/// </summary>
internal sealed class DashDownloader
{
    private readonly HttpClient _http;
    private readonly AppSettings _settings;

    public DashDownloader(HttpClient http, AppSettings settings)
    {
        _http = http;
        _settings = settings;
    }

    public async Task DownloadAsync(
        DownloadTask task,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var manifestUri = new Uri(task.Url);
        var text = await MediaHttp.GetStringAsync(_http, manifestUri, task.RequestHeaders, cancellationToken);
        var manifest = DashManifestParser.Parse(text, manifestUri);

        if (manifest.IsLive)
        {
            throw new InvalidOperationException("暂不支持直播 DASH 流（type=\"dynamic\"）");
        }

        var video = manifest.Tracks
            .Where(track => track.ContentType == "video")
            .OrderByDescending(track => track.Bandwidth)
            .FirstOrDefault();
        var audio = manifest.Tracks
            .Where(track => track.ContentType == "audio")
            .OrderByDescending(track => track.Bandwidth)
            .FirstOrDefault();
        var primary = video ?? audio
            ?? throw new InvalidDataException("DASH 清单中没有可下载的音频或视频轨道");

        task.FilePath = Path.ChangeExtension(task.FilePath, ".mp4");
        task.PartPath = task.FilePath + ".swiftdl";
        task.SupportsRange = false;
        task.TotalBytes = -1;
        task.DownloadedBytes = 0;

        var connections = Math.Clamp(
            Math.Min(_settings.ConnectionsPerTask, Math.Max(1, primary.SegmentUrls.Count)),
            1,
            AppSettings.ConnectionLimit);
        task.ConnectionCount = connections;

        var partsDirectory = task.PartPath + ".parts";
        TryDeleteDirectory(partsDirectory);
        Directory.CreateDirectory(partsDirectory);

        var total = new long[1];

        void Report(long bytes)
        {
            var value = Interlocked.Add(ref total[0], bytes);
            task.DownloadedBytes = value;
            progress?.Report(new DownloadProgress(task.Id, value, -1));
        }

        try
        {
            var videoPath = Path.Combine(partsDirectory, "video.mp4");
            await DownloadTrackAsync(video ?? primary, videoPath, connections, Report, task, cancellationToken);

            if (video is null || audio is null)
            {
                File.Move(videoPath, task.PartPath, overwrite: true);
            }
            else
            {
                var audioPath = Path.Combine(partsDirectory, "audio.mp4");
                await DownloadTrackAsync(audio, audioPath, connections, Report, task, cancellationToken);
                Mux(videoPath, audioPath, task.PartPath);
            }

            task.DownloadedBytes = total[0];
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
    }

    private async Task DownloadTrackAsync(
        DashTrack track,
        string outputPath,
        int connections,
        Action<long> report,
        DownloadTask task,
        CancellationToken cancellationToken)
    {
        var files = new List<string>(track.SegmentUrls.Count + 1);

        if (track.InitUrl is not null)
        {
            var initPath = outputPath + ".init";
            var written = await MediaHttp.DownloadToFileAsync(
                _http,
                new Uri(track.InitUrl),
                initPath,
                task.RequestHeaders,
                byteOffset: null,
                byteLength: null,
                aesKey: null,
                iv: null,
                cancellationToken);
            report(written);
            files.Add(initPath);
        }

        var ordered = new string[track.SegmentUrls.Count];
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = connections,
            CancellationToken = cancellationToken
        };

        await Parallel.ForEachAsync(
            Enumerable.Range(0, track.SegmentUrls.Count),
            options,
            async (index, token) =>
            {
                var path = Path.Combine(Path.GetDirectoryName(outputPath)!, $"seg-{index:D6}.part");
                var written = await MediaHttp.DownloadToFileAsync(
                    _http,
                    new Uri(track.SegmentUrls[index]),
                    path,
                    task.RequestHeaders,
                    byteOffset: null,
                    byteLength: null,
                    aesKey: null,
                    iv: null,
                    token);
                ordered[index] = path;
                report(written);
            });

        files.AddRange(ordered);
        await MediaHttp.ConcatAsync(files, outputPath, cancellationToken);
    }

    /// <summary>用 ffmpeg 无损合并音视频轨（-c copy）。</summary>
    private void Mux(string videoPath, string audioPath, string outputPath)
    {
        var ffmpeg = FindFfmpeg()
            ?? throw new InvalidOperationException(
                "DASH 音视频合并需要 ffmpeg：请将 ffmpeg（LGPL 构建）加入 PATH，或设置环境变量 SWIFTLD_FFMPEG 指向可执行文件");

        var startInfo = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };

        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(videoPath);
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(audioPath);
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("copy");
        startInfo.ArgumentList.Add("-movflags");
        startInfo.ArgumentList.Add("+faststart");
        // 输出是 .swiftdl 临时文件，需显式指定容器格式。
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("mp4");
        startInfo.ArgumentList.Add(outputPath);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动 ffmpeg 进程");

        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0 || !File.Exists(outputPath))
        {
            throw new InvalidOperationException($"ffmpeg 合并失败（退出码 {process.ExitCode}）：{error.Trim()}");
        }
    }

    private static string? FindFfmpeg()
    {
        var configured = Environment.GetEnvironmentVariable("SWIFTLD_FFMPEG");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in new[] { "ffmpeg.exe", "ffmpeg" })
            {
                try
                {
                    var candidate = Path.Combine(directory.Trim(), name);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch (ArgumentException)
                {
                    // PATH 中存在非法字符时忽略。
                }
            }
        }

        return null;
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
