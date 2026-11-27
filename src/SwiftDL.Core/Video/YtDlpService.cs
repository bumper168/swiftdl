using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SwiftDL.Core.Models;

namespace SwiftDL.Core.Video;

/// <summary>一个可选清晰度。NeedsMerge 表示音视频分离，需要 ffmpeg 合并。</summary>
public sealed record VideoFormat(
    string FormatId,
    string Ext,
    int? Height,
    string VideoCodec,
    string AudioCodec,
    long? Size,
    double? Bitrate,
    bool NeedsMerge)
{
    public string Label
    {
        get
        {
            var quality = Height is > 0 ? $"{Height}p" : "original";
            var size = Size is > 0 ? $" · {Size.Value / 1024.0 / 1024.0:0.#} MB" : string.Empty;
            var codec = VideoCodec.Contains("av01", StringComparison.OrdinalIgnoreCase) ? "AV1"
                : VideoCodec.Contains("vp9", StringComparison.OrdinalIgnoreCase) ? "VP9"
                : VideoCodec.Contains("hev", StringComparison.OrdinalIgnoreCase) ? "HEVC"
                : VideoCodec.Contains("avc", StringComparison.OrdinalIgnoreCase) ? "H.264"
                : VideoCodec;
            return $"{quality} · {Ext}{size} · {codec}";
        }
    }
}

/// <summary>解析结果：标题、时长、可选格式。</summary>
public sealed record VideoInfo(
    string Title,
    string SourceUrl,
    TimeSpan? Duration,
    IReadOnlyList<VideoFormat> Formats);

/// <summary>下载进度。</summary>
public sealed record VideoProgress(double Percent, string? Speed, string? Eta);

/// <summary>
/// yt-dlp 封装：按需下载解析组件，解析页面链接，并调用 yt-dlp 下载（含 ffmpeg 合并）。
/// 只处理公开可下载内容，不涉及 DRM 绕过。
/// </summary>
public sealed class YtDlpService
{
    private const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    private const string FfmpegUrl =
        "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";

    private readonly HttpClient _http;
    private readonly string _proxyUrl;

    public YtDlpService(HttpClient http, string? proxyUrl = null)
    {
        _http = http;
        _proxyUrl = (proxyUrl ?? string.Empty).Trim();
    }

    public static string ToolsDirectory => Path.Combine(AppSettings.DataDirectory, "tools");

    public static string YtDlpPath => Path.Combine(ToolsDirectory, "yt-dlp.exe");

    public static string FfmpegPath => Path.Combine(ToolsDirectory, "ffmpeg.exe");

    public bool HasYtDlp => File.Exists(YtDlpPath) && new FileInfo(YtDlpPath).Length > 0;

    public bool HasFfmpeg => File.Exists(FfmpegPath) && new FileInfo(FfmpegPath).Length > 0;

    /// <summary>确保 yt-dlp.exe 存在，不存在则从官方 Release 下载。</summary>
    public async Task EnsureYtDlpAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (HasYtDlp)
        {
            return;
        }

        Directory.CreateDirectory(ToolsDirectory);
        await DownloadFileAsync(YtDlpUrl, YtDlpPath, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>确保 ffmpeg.exe 存在（仅音视频分离的清晰度需要）。</summary>
    public async Task EnsureFfmpegAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (HasFfmpeg)
        {
            return;
        }

        Directory.CreateDirectory(ToolsDirectory);
        var zip = Path.Combine(ToolsDirectory, "ffmpeg.zip");
        await DownloadFileAsync(FfmpegUrl, zip, progress, cancellationToken).ConfigureAwait(false);

        using (var archive = ZipFile.OpenRead(zip))
        {
            var entry = archive.Entries.FirstOrDefault(item =>
                item.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                throw new InvalidOperationException("ffmpeg.exe not found in archive");
            }

            var temp = FfmpegPath + ".tmp";
            entry.ExtractToFile(temp, overwrite: true);
            File.Move(temp, FfmpegPath, overwrite: true);
        }

        try
        {
            File.Delete(zip);
        }
        catch (Exception)
        {
            // 删除临时包失败不影响使用。
        }
    }

    private async Task DownloadFileAsync(string url, string path, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var temp = path + ".download";
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? 0;
        var received = 0L;

        await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var output = File.Create(temp))
        {
            var buffer = new byte[128 * 1024];
            while (true)
            {
                var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                received += read;
                if (total > 0)
                {
                    progress?.Report(received * 100.0 / total);
                }
            }
        }

        File.Move(temp, path, overwrite: true);
    }

    /// <summary>用 yt-dlp 解析页面，返回清晰度列表（按分辨率从高到低）。</summary>
    public async Task<VideoInfo> AnalyzeAsync(string url, CancellationToken cancellationToken = default)
    {
        await EnsureYtDlpAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

        var arguments = new List<string>
        {
            YtDlpPath, "--dump-single-json", "--no-playlist", "--no-warnings", "--no-progress"
        };
        arguments.AddRange(ProxyArguments());
        arguments.Add(url);

        var output = await RunAsync(
            arguments.ToArray(),
            TimeSpan.FromSeconds(150),
            cancellationToken).ConfigureAwait(false);

        using var document = JsonDocument.Parse(output);
        var root = document.RootElement;

        var title = root.TryGetProperty("title", out var titleElement) && titleElement.ValueKind == JsonValueKind.String
            ? titleElement.GetString() ?? Path.GetFileName(url)
            : Path.GetFileName(url);

        var sourceUrl = root.TryGetProperty("webpage_url", out var urlElement) && urlElement.ValueKind == JsonValueKind.String
            ? urlElement.GetString() ?? url
            : url;

        TimeSpan? duration = null;
        if (root.TryGetProperty("duration", out var durationElement) && durationElement.ValueKind == JsonValueKind.Number)
        {
            duration = TimeSpan.FromSeconds(durationElement.GetDouble());
        }

        var formats = new List<VideoFormat>();
        if (root.TryGetProperty("formats", out var formatsElement) && formatsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var format in formatsElement.EnumerateArray())
            {
                var video = format.TryGetProperty("vcodec", out var v) ? v.GetString() : null;
                if (video is null || video == "none")
                {
                    continue;
                }

                int? height = null;
                if (format.TryGetProperty("height", out var h) && h.ValueKind == JsonValueKind.Number)
                {
                    height = (int)h.GetDouble();
                }

                if (height is <= 0)
                {
                    continue;
                }

                var id = format.TryGetProperty("format_id", out var idElement) ? idElement.GetString() : null;
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var ext = format.TryGetProperty("ext", out var extElement) ? extElement.GetString() ?? "mp4" : "mp4";
                var audio = format.TryGetProperty("acodec", out var a) ? a.GetString() ?? "none" : "none";

                long? size = null;
                if (format.TryGetProperty("filesize", out var fs) && fs.ValueKind == JsonValueKind.Number)
                {
                    size = (long)fs.GetDouble();
                }
                else if (format.TryGetProperty("filesize_approx", out var fa) && fa.ValueKind == JsonValueKind.Number)
                {
                    size = (long)fa.GetDouble();
                }

                double? bitrate = null;
                if (format.TryGetProperty("tbr", out var tbr) && tbr.ValueKind == JsonValueKind.Number)
                {
                    bitrate = tbr.GetDouble();
                }

                var needsMerge = audio == "none";
                formats.Add(new VideoFormat(id!, ext, height, video, audio, size, bitrate, needsMerge));
            }
        }

        // 直链/通用站点：yt-dlp 只给出一个 url，没有高度信息，这里合成一条"原始文件"选项。
        if (formats.Count == 0 && root.TryGetProperty("url", out var directUrl) &&
            directUrl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(directUrl.GetString()))
        {
            var direct = directUrl.GetString()!;
            var extension = Uri.TryCreate(direct, UriKind.Absolute, out var directUri)
                ? Path.GetExtension(directUri.AbsolutePath)
                : string.Empty;
            if (extension.Length is < 2 or > 6)
            {
                extension = ".mp4";
            }

            long? size = null;
            if (root.TryGetProperty("filesize", out var directSize) && directSize.ValueKind == JsonValueKind.Number)
            {
                size = (long)directSize.GetDouble();
            }

            formats.Add(new VideoFormat("best", extension.TrimStart('.'), null, "original", "original", size, null, false));
        }

        // 同一分辨率只留一条（优先「音视频合一」的，再按码率排序）。
        var best = formats
            .GroupBy(item => item.Height)
            .Select(group => group
                .OrderByDescending(item => !item.NeedsMerge)
                .ThenByDescending(item => item.Bitrate ?? 0)
                .First())
            .OrderByDescending(item => item.Height ?? 0)
            .ThenByDescending(item => !item.NeedsMerge)
            .ToList();

        return new VideoInfo(title, sourceUrl, duration, best);
    }

    /// <summary>调用 yt-dlp 下载选中格式到保存目录；音视频分离时自动准备 ffmpeg。</summary>
    public async Task DownloadAsync(
        VideoInfo info,
        VideoFormat format,
        string saveDirectory,
        IProgress<VideoProgress>? progress,
        IProgress<double>? toolProgress = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureYtDlpAsync(toolProgress, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(saveDirectory);

        var ffmpegNeeded = format.NeedsMerge;
        if (ffmpegNeeded)
        {
            await EnsureFfmpegAsync(toolProgress, cancellationToken).ConfigureAwait(false);
        }

        var outputTemplate = Path.Combine(saveDirectory, "%(title)s.%(ext)s");
        var arguments = new List<string>
        {
            YtDlpPath,
            "-f", ffmpegNeeded ? $"{format.FormatId}+bestaudio/{format.FormatId}" : format.FormatId,
            "--no-playlist",
            "--newline",
            "--no-warnings",
            "-o", outputTemplate
        };

        if (ffmpegNeeded)
        {
            arguments.Add("--ffmpeg-location");
            arguments.Add(FfmpegPath);
            arguments.Add("--merge-output-format");
            arguments.Add("mp4");
        }

        if (_proxyUrl.Length > 0)
        {
            arguments.Add("--proxy");
            arguments.Add(_proxyUrl);
        }

        await RunStreamingAsync(arguments.ToArray(), info.SourceUrl, progress, cancellationToken).ConfigureAwait(false);
    }

    private string[] ProxyArguments() => _proxyUrl.Length > 0 ? ["--proxy", _proxyUrl] : [];

    private static async Task<string> RunAsync(string[] arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(arguments[0])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            }
        };

        for (var index = 1; index < arguments.Length; index++)
        {
            process.StartInfo.ArgumentList.Add(arguments[index]);
        }

        using var timeoutToken = new CancellationTokenSource(timeout);
        using var linked = timeoutToken.Token.IsCancellationRequested
            ? new CancellationTokenSource()
            : CancellationTokenSource.CreateLinkedTokenSource(timeoutToken.Token, cancellationToken);

        process.Start();
        var stdout = process.StandardOutput.ReadToEndAsync(linked.Token);
        var stderr = process.StandardError.ReadToEndAsync(linked.Token);

        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        var text = await stdout.ConfigureAwait(false);
        var errorText = await stderr.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(errorText.Trim() is { Length: > 0 } message ? message : "yt-dlp failed");
        }

        return text;
    }

    private static async Task RunStreamingAsync(
        string[] arguments,
        string url,
        IProgress<VideoProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(arguments[0])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            }
        };

        for (var index = 1; index < arguments.Length; index++)
        {
            process.StartInfo.ArgumentList.Add(arguments[index]);
        }

        process.StartInfo.ArgumentList.Add(url);

        process.Start();

        var errorBuffer = new StringBuilder();
        _ = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                if (errorBuffer.Length < 4000)
                {
                    errorBuffer.AppendLine(line);
                }

                ReportProgress(line, progress);
            }
        }, cancellationToken);

        try
        {
            while (await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                ReportProgress(line, progress);
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                errorBuffer.ToString().Trim() is { Length: > 0 } message ? message : "yt-dlp download failed");
        }
    }

    private static void ReportProgress(string line, IProgress<VideoProgress>? progress)
    {
        if (progress is null || !line.Contains("[download]", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var percentIndex = line.IndexOf('%');
        if (percentIndex <= 0)
        {
            return;
        }

        var start = percentIndex;
        while (start > 0 && (char.IsDigit(line[start - 1]) || line[start - 1] == '.'))
        {
            start--;
        }

        if (!double.TryParse(line[start..percentIndex], out var percent))
        {
            return;
        }

        string? speed = null;
        string? eta = null;
        var speedIndex = line.IndexOf(" at ", StringComparison.OrdinalIgnoreCase);
        if (speedIndex > 0)
        {
            var rest = line[(speedIndex + 4)..].Trim();
            var parts = rest.Split(' ', 2);
            speed = parts.Length > 0 ? parts[0].Trim() : null;
            if (parts.Length > 1)
            {
                var etaIndex = parts[1].IndexOf("ETA", StringComparison.OrdinalIgnoreCase);
                eta = etaIndex >= 0 ? parts[1][etaIndex..].Trim() : null;
            }
        }

        progress.Report(new VideoProgress(percent, speed, eta));
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
            // 进程已退出。
        }
    }
}
