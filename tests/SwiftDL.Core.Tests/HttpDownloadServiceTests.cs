using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Core.Tests;

public sealed class HttpDownloadServiceTests
{
    private const long Megabyte = 1024L * 1024L;

    [Fact]
    public async Task SegmentedDownload_ProducesIdenticalFile()
    {
        using var directory = new TestDirectory();
        var source = directory.File("source.bin");
        TestFiles.CreateRandomFile(source, (int)(16 * Megabyte));
        var expected = TestFiles.Sha256(source);

        await using var server = new RangeTestServer(source);
        using var store = new DownloadStore(directory.File("swiftdl.db"));
        var service = new HttpDownloadService(
            new AppSettings { SaveDirectory = directory.Root, ConnectionsPerTask = 8 },
            store);

        var task = TestFiles.CreateTask(directory, server.Url, "download.bin");
        await service.DownloadAsync(task, null, CancellationToken.None);

        Assert.True(File.Exists(task.FilePath));
        Assert.False(File.Exists(task.PartPath));
        Assert.Equal(expected, TestFiles.Sha256(task.FilePath));
        Assert.Equal(16 * Megabyte, task.TotalBytes);
        Assert.Equal(16 * Megabyte, task.DownloadedBytes);
        Assert.True(task.SupportsRange);
        Assert.Equal(8, task.ConnectionCount);

        // 1 次探测 + 至少 8 个分段请求。
        Assert.True(server.RangeRequestCount >= 8, $"实际 Range 请求数：{server.RangeRequestCount}");
    }

    [Fact]
    public async Task ServerWithoutRange_FallsBackToSingleConnection()
    {
        using var directory = new TestDirectory();
        var source = directory.File("source.bin");
        TestFiles.CreateRandomFile(source, (int)(4 * Megabyte));
        var expected = TestFiles.Sha256(source);

        await using var server = new RangeTestServer(source) { SupportsRange = false };
        using var store = new DownloadStore(directory.File("swiftdl.db"));
        var service = new HttpDownloadService(
            new AppSettings { SaveDirectory = directory.Root, ConnectionsPerTask = 8 },
            store);

        var task = TestFiles.CreateTask(directory, server.Url, "download.bin");
        await service.DownloadAsync(task, null, CancellationToken.None);

        Assert.Equal(expected, TestFiles.Sha256(task.FilePath));
        Assert.False(task.SupportsRange);
        Assert.Equal(1, task.ConnectionCount);
        Assert.Equal(0, server.RangeRequestCount);
        Assert.False(File.Exists(task.PartPath));
    }

    [Fact]
    public async Task CancelThenResume_ContinuesFromBreakpoint()
    {
        using var directory = new TestDirectory();
        var source = directory.File("source.bin");
        TestFiles.CreateRandomFile(source, (int)(16 * Megabyte));
        var expected = TestFiles.Sha256(source);

        await using var server = new RangeTestServer(source) { RateBytesPerSecond = 256 * 1024 };
        using var store = new DownloadStore(directory.File("swiftdl.db"));
        var service = new HttpDownloadService(
            new AppSettings { SaveDirectory = directory.Root, ConnectionsPerTask = 8 },
            store);

        var task = TestFiles.CreateTask(directory, server.Url, "download.bin");
        using var cts = new CancellationTokenSource();

        var download = service.DownloadAsync(task, null, cts.Token);
        await TestFiles.WaitUntilAsync(() => server.BytesServed > Megabyte);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);

        var segments = store.LoadSegments(task.Id);
        Assert.NotEmpty(segments);
        var done = segments.Sum(segment => segment.DoneBytes);
        Assert.True(done > 0);
        Assert.True(done < task.TotalBytes);
        Assert.True(File.Exists(task.PartPath));
        Assert.False(File.Exists(task.FilePath));

        // 续传时只需要补齐剩余字节，而不是重新下载整个文件。
        server.ResetCounters();
        server.RateBytesPerSecond = 0;
        await service.DownloadAsync(task, null, CancellationToken.None);

        Assert.Equal(expected, TestFiles.Sha256(task.FilePath));
        Assert.True(server.BytesServed < task.TotalBytes, $"续传实际传输：{server.BytesServed}");
    }

    [Fact]
    public async Task ChangedETag_DiscardsStaleSegmentsAndRedownloads()
    {
        using var directory = new TestDirectory();
        var source = directory.File("source.bin");
        TestFiles.CreateRandomFile(source, (int)(8 * Megabyte));
        var expected = TestFiles.Sha256(source);

        await using var server = new RangeTestServer(source);
        using var store = new DownloadStore(directory.File("swiftdl.db"));
        var service = new HttpDownloadService(
            new AppSettings { SaveDirectory = directory.Root, ConnectionsPerTask = 4 },
            store);

        var task = TestFiles.CreateTask(directory, server.Url, "download.bin");

        // 伪造一份“已下载完成但内容无效”的旧断点，ETag 与服务器不一致。
        task.TotalBytes = 8 * Megabyte;
        task.ETag = "\"stale-etag\"";
        task.DownloadedBytes = task.TotalBytes;
        store.SaveTask(task);

        var staleSegments = HttpDownloadService.PlanSegments(task.Id, task.TotalBytes, 4);
        foreach (var segment in staleSegments)
        {
            segment.DoneBytes = segment.Length;
        }

        store.ReplaceSegments(task.Id, staleSegments);
        File.WriteAllBytes(task.PartPath, new byte[(int)task.TotalBytes]);

        await service.DownloadAsync(task, null, CancellationToken.None);

        Assert.Equal(expected, TestFiles.Sha256(task.FilePath));
        Assert.NotEqual("\"stale-etag\"", task.ETag);
        Assert.Equal(task.TotalBytes, task.DownloadedBytes);
    }
}
