using System.Diagnostics;
using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Core.Tests;

public sealed class SpeedLimitIntegrationTests
{
    [Fact]
    public async Task GlobalSpeedLimit_ThrottlesHttpDownload()
    {
        using var directory = new TestDirectory();
        var source = directory.File("source.bin");
        TestFiles.CreateRandomFile(source, 512 * 1024);
        var expected = TestFiles.Sha256(source);

        await using var server = new RangeTestServer(source);
        using var store = new DownloadStore(directory.File("swiftdl.db"));
        var service = new HttpDownloadService(
            new AppSettings { SaveDirectory = directory.Root, SpeedLimitKBps = 256 },
            store);

        var task = TestFiles.CreateTask(directory, server.Url, "limited.bin");

        var watch = Stopwatch.StartNew();
        await service.DownloadAsync(task, null, CancellationToken.None);
        watch.Stop();

        Assert.Equal(expected, TestFiles.Sha256(task.FilePath));

        // 512KB 按 256KB/s 限速至少需要约 2 秒。
        Assert.True(watch.ElapsedMilliseconds >= 1200, $"限速未生效，耗时 {watch.ElapsedMilliseconds}ms");
    }
}
