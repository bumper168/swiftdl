using SwiftDL.Core;
using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Desktop;

/// <summary>
/// 无界面下载：SwiftDL.Desktop --download URL [--dir 目录] [--wait 秒]
/// 主要给 Linux 服务器、脚本和无桌面环境用，也方便验证下载引擎。
/// </summary>
internal static class CliDownloader
{
    public static async Task<int> RunAsync(string[] args)
    {
        var url = string.Empty;
        var directory = string.Empty;
        var waitSeconds = 0;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--download" when i + 1 < args.Length:
                    url = args[++i];
                    break;
                case "--dir" when i + 1 < args.Length:
                    directory = args[++i];
                    break;
                case "--wait" when i + 1 < args.Length && int.TryParse(args[i + 1], out var seconds):
                    waitSeconds = seconds;
                    i++;
                    break;
            }
        }

        if (url.Length == 0)
        {
            Console.Error.WriteLine("usage: SwiftDL.Desktop --download <url> [--dir <folder>] [--wait <seconds>]");
            return 2;
        }

        var settings = AppSettings.LoadOrCreate();
        if (directory.Length > 0)
        {
            settings.SaveDirectory = directory;
        }

        Directory.CreateDirectory(settings.SaveDirectory);

        var store = new DownloadStore(Path.Combine(AppSettings.DataDirectory, "swiftdl.db"));
        var dispatcher = new DownloadDispatcher(settings, store);
        using var manager = new DownloadManager(dispatcher, store, settings);

        using var cancellation = new CancellationTokenSource();
        _ = manager.RunAsync(cancellation.Token);

        var task = manager.Enqueue(url);
        Console.WriteLine($"queued {task.FileName} -> {task.FilePath}");

        var deadline = waitSeconds > 0 ? DateTime.UtcNow.AddSeconds(waitSeconds) : DateTime.MaxValue;
        var lastPercent = -1;

        while (DateTime.UtcNow < deadline)
        {
            var current = manager.Tasks.FirstOrDefault(t => t.Id == task.Id);
            if (current is null)
            {
                break;
            }

            var percent = (int)Math.Round(current.Progress * 100);
            if (percent != lastPercent)
            {
                lastPercent = percent;
                Console.WriteLine($"{percent,3}%  {current.Status}  {FormatSpeed(current.SpeedBytesPerSecond)}");
            }

            if (current.Status is DownloadStatus.Completed)
            {
                Console.WriteLine($"done {current.FilePath} ({current.TotalBytes} bytes)");
                await manager.ShutdownAsync(TimeSpan.FromSeconds(3));
                cancellation.Cancel();
                return 0;
            }

            if (current.Status is DownloadStatus.Failed or DownloadStatus.Canceled)
            {
                Console.Error.WriteLine($"failed: {current.ErrorMessage}");
                await manager.ShutdownAsync(TimeSpan.FromSeconds(3));
                cancellation.Cancel();
                return 1;
            }

            await Task.Delay(500);
        }

        Console.WriteLine("timeout");
        await manager.ShutdownAsync(TimeSpan.FromSeconds(3));
        cancellation.Cancel();
        return 1;
    }

    private static string FormatSpeed(double bytesPerSecond) =>
        bytesPerSecond < 1024
            ? $"{bytesPerSecond} B/s"
            : bytesPerSecond < 1024 * 1024
                ? $"{bytesPerSecond / 1024.0:0.#} KB/s"
                : $"{bytesPerSecond / (1024.0 * 1024):0.##} MB/s";
}
