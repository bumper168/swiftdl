using System.Diagnostics;
using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Core.Tests;

public sealed class DashDownloaderTests
{
    /// <summary>
    /// 端到端验证：用 ffmpeg 现场生成 DASH（音视频分离），经本地 HTTP 服务器下载后
    /// 由 DashDownloader 调 ffmpeg 合并，并用 ffprobe 确认结果同时包含视频与音频。
    /// 未安装 ffmpeg 时跳过。
    /// </summary>
    [Fact]
    public async Task SeparateTracks_AreDownloadedAndMuxed()
    {
        var ffmpeg = FindTool("ffmpeg");
        var ffprobe = FindTool("ffprobe");
        if (ffmpeg is null || ffprobe is null)
        {
            return;
        }

        using var directory = new TestDirectory();
        await using var server = new MediaTestServer();

        var package = directory.File("dash");
        Directory.CreateDirectory(package);
        var manifestPath = Path.Combine(package, "out.mpd");

        var startInfo = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            // ffmpeg 的 DASH 分片按进程工作目录落盘，必须与 MPD 放在同一目录。
            WorkingDirectory = package
        };
        foreach (var argument in new[]
                 {
                     "-y", "-hide_banner", "-loglevel", "error",
                     "-f", "lavfi", "-i", "testsrc=duration=2:size=160x120:rate=25",
                     "-f", "lavfi", "-i", "sine=frequency=440:duration=2:sample_rate=44100",
                     "-c:v", "mpeg4", "-q:v", "5",
                     "-c:a", "aac", "-b:a", "64k",
                     "-f", "dash", "-seg_duration", "1", "-use_template", "1", "-use_timeline", "1",
                     "-init_seg_name", "init-$RepresentationID$.m4s",
                     "-media_seg_name", "chunk-$RepresentationID$-$Number%05d$.m4s",
                     manifestPath
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using (var process = Process.Start(startInfo)!)
        {
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, $"ffmpeg 生成 DASH 失败：{error}");
        }

        Assert.True(File.Exists(manifestPath), "ffmpeg 未生成 MPD");

        foreach (var file in Directory.GetFiles(package))
        {
            var name = Path.GetFileName(file);
            var bytes = await File.ReadAllBytesAsync(file);
            if (name.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase))
            {
                server.AddText($"/dash/{name}", System.Text.Encoding.UTF8.GetString(bytes), "application/dash+xml");
            }
            else
            {
                server.AddBinary($"/dash/{name}", bytes);
            }
        }

        using var store = new DownloadStore(directory.File("swiftdl.db"));
        var service = new HttpDownloadService(
            new AppSettings { SaveDirectory = directory.Root, ConnectionsPerTask = 4 },
            store);
        var task = TestFiles.CreateTask(directory, server.UrlFor("/dash/out.mpd"), "movie.mpd");

        await service.DownloadAsync(task, null, CancellationToken.None);

        Assert.EndsWith(".mp4", task.FilePath, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(task.FilePath));
        Assert.True(new FileInfo(task.FilePath).Length > 0);
        Assert.False(File.Exists(task.PartPath));

        var probeInfo = new ProcessStartInfo(ffprobe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[]
                 {
                     "-v", "error",
                     "-show_entries", "stream=codec_type",
                     "-of", "csv=p=0",
                     task.FilePath
                 })
        {
            probeInfo.ArgumentList.Add(argument);
        }

        using var probe = Process.Start(probeInfo)!;
        var output = probe.StandardOutput.ReadToEnd();
        probe.WaitForExit();

        Assert.Equal(0, probe.ExitCode);
        Assert.Contains("video", output);
        Assert.Contains("audio", output);
    }

    private static string? FindTool(string name)
    {
        var configuredDirectory = Environment.GetEnvironmentVariable("SWIFTLD_FFMPEG");
        if (!string.IsNullOrWhiteSpace(configuredDirectory))
        {
            var directory = Path.GetDirectoryName(configuredDirectory);
            var candidate = directory is null ? null : Path.Combine(directory, name + ".exe");
            if (candidate is not null && File.Exists(candidate))
            {
                return candidate;
            }
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var fileName in new[] { name + ".exe", name })
            {
                var candidate = Path.Combine(directory.Trim(), fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
