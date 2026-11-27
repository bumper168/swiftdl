using System.Net.Http;
using SwiftDL.Core.Media;
using Xunit;

namespace SwiftDL.Core.Tests;

/// <summary>媒体分片下载的空闲超时行为：假死时明确失败，用户取消时不被误报为超时。</summary>
public sealed class MediaHttpTests
{
    [Fact]
    public async Task DownloadToFile_ThrowsTimeout_WhenServerSendsNoData()
    {
        await using var server = new MediaTestServer();
        server.AddStall("/video.mp4", 1024 * 1024);

        using var http = new HttpClient();
        var target = Path.Combine(Path.GetTempPath(), $"swiftdl-{Guid.NewGuid():N}.part");

        try
        {
            var ex = await Assert.ThrowsAsync<TimeoutException>(() => MediaHttp.DownloadToFileAsync(
                http,
                new Uri(server.UrlFor("/video.mp4")),
                target,
                headers: null,
                byteOffset: null,
                byteLength: null,
                aesKey: null,
                iv: null,
                CancellationToken.None,
                idleTimeout: TimeSpan.FromSeconds(1)));

            Assert.Contains("未收到数据", ex.Message);
        }
        finally
        {
            File.Delete(target);
        }
    }

    [Fact]
    public async Task DownloadToFile_ReportsCancellation_NotTimeout()
    {
        await using var server = new MediaTestServer();
        server.AddStall("/video.mp4", 1024 * 1024);

        using var http = new HttpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var target = Path.Combine(Path.GetTempPath(), $"swiftdl-{Guid.NewGuid():N}.part");

        try
        {
            var ex = await Record.ExceptionAsync(() => MediaHttp.DownloadToFileAsync(
                http,
                new Uri(server.UrlFor("/video.mp4")),
                target,
                headers: null,
                byteOffset: null,
                byteLength: null,
                aesKey: null,
                iv: null,
                cts.Token,
                idleTimeout: TimeSpan.FromSeconds(30)));

            Assert.IsAssignableFrom<OperationCanceledException>(ex);
            Assert.IsNotType<TimeoutException>(ex);
        }
        finally
        {
            File.Delete(target);
        }
    }
}
