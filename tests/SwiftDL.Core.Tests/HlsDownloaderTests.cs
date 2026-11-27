using System.Security.Cryptography;
using System.Text;
using SwiftDL.Core.Media;
using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Core.Tests;

public sealed class HlsDownloaderTests
{
    [Fact]
    public async Task MasterPlaylist_DownloadsHighestBandwidthVariant()
    {
        using var directory = new TestDirectory();
        await using var server = new MediaTestServer();

        var low = AddMediaPlaylist(server, "/low/index.m3u8", 3, 64 * 1024);
        var high = AddMediaPlaylist(server, "/high/index.m3u8", 3, 128 * 1024);
        server.AddText(
            "/master.m3u8",
            """
            #EXTM3U
            #EXT-X-STREAM-INF:BANDWIDTH=800000,RESOLUTION=640x360
            low/index.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=2400000,RESOLUTION=1280x720
            high/index.m3u8
            """);

        var task = await DownloadAsync(directory, server.UrlFor("/master.m3u8"), "movie.m3u8");

        Assert.EndsWith(".ts", task.FilePath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Concat(high), await File.ReadAllBytesAsync(task.FilePath));
        Assert.True(task.ConnectionCount >= 2);
        Assert.False(File.Exists(task.PartPath));
    }

    [Fact]
    public async Task EncryptedPlaylist_DecryptsAes128Segments()
    {
        using var directory = new TestDirectory();
        await using var server = new MediaTestServer();

        var key = RandomNumberGenerator.GetBytes(16);
        var plainSegments = new byte[3][];
        var playlist = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:2\n");
        playlist.Append("#EXT-X-KEY:METHOD=AES-128,URI=\"key.bin\"\n");

        for (var i = 0; i < plainSegments.Length; i++)
        {
            var plain = RandomNumberGenerator.GetBytes(96 * 1024);
            plainSegments[i] = plain;

            using var aes = Aes.Create();
            aes.Key = key;
            var encrypted = aes.EncryptCbc(plain, MediaHttp.IvFromSequence(i), PaddingMode.PKCS7);
            server.AddBinary($"/aes/seg{i}.ts", encrypted);

            playlist.Append($"#EXTINF:2.0,\nseg{i}.ts\n");
        }

        playlist.Append("#EXT-X-ENDLIST\n");
        server.AddBinary("/aes/key.bin", key);
        server.AddText("/aes/index.m3u8", playlist.ToString());

        var task = await DownloadAsync(directory, server.UrlFor("/aes/index.m3u8"), "encrypted.m3u8");

        Assert.Equal(Concat(plainSegments), await File.ReadAllBytesAsync(task.FilePath));
    }

    [Fact]
    public async Task Fmp4Playlist_IncludesInitSegmentAndUsesMp4Extension()
    {
        using var directory = new TestDirectory();
        await using var server = new MediaTestServer();

        var init = RandomNumberGenerator.GetBytes(1024);
        var segments = new byte[2][];
        var playlist = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-TARGETDURATION:2\n");
        playlist.Append("#EXT-X-MAP:URI=\"init.mp4\"\n");

        server.AddBinary("/fmp4/init.mp4", init);
        for (var i = 0; i < 2; i++)
        {
            segments[i] = RandomNumberGenerator.GetBytes(64 * 1024);
            server.AddBinary($"/fmp4/seg{i}.m4s", segments[i]);
            playlist.Append($"#EXTINF:2.0,\nseg{i}.m4s\n");
        }

        playlist.Append("#EXT-X-ENDLIST\n");
        server.AddText("/fmp4/index.m3u8", playlist.ToString());

        var task = await DownloadAsync(directory, server.UrlFor("/fmp4/index.m3u8"), "clip.m3u8");

        Assert.EndsWith(".mp4", task.FilePath, StringComparison.OrdinalIgnoreCase);
        var expected = init.Concat(segments[0]).Concat(segments[1]).ToArray();
        Assert.Equal(expected, await File.ReadAllBytesAsync(task.FilePath));
    }

    [Fact]
    public async Task LivePlaylist_IsRejected()
    {
        using var directory = new TestDirectory();
        await using var server = new MediaTestServer();
        server.AddText(
            "/live/index.m3u8",
            """
            #EXTM3U
            #EXT-X-TARGETDURATION:4
            #EXTINF:4.0,
            seg0.ts
            """);

        using var store = new DownloadStore(directory.File("swiftdl.db"));
        var service = new HttpDownloadService(
            new AppSettings { SaveDirectory = directory.Root, ConnectionsPerTask = 2 },
            store);
        var task = TestFiles.CreateTask(directory, server.UrlFor("/live/index.m3u8"), "live.m3u8");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.DownloadAsync(task, null, CancellationToken.None));
        Assert.False(File.Exists(task.FilePath));
    }

    private static async Task<DownloadTask> DownloadAsync(TestDirectory directory, string url, string fileName)
    {
        using var store = new DownloadStore(directory.File("swiftdl.db"));
        var service = new HttpDownloadService(
            new AppSettings { SaveDirectory = directory.Root, ConnectionsPerTask = 4 },
            store);
        var task = TestFiles.CreateTask(directory, url, fileName);
        await service.DownloadAsync(task, null, CancellationToken.None);
        return task;
    }

    private static byte[][] AddMediaPlaylist(MediaTestServer server, string path, int count, int size)
    {
        var folder = path[..path.LastIndexOf('/')];
        var playlist = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:2\n#EXT-X-MEDIA-SEQUENCE:0\n");
        var segments = new byte[count][];

        for (var i = 0; i < count; i++)
        {
            segments[i] = RandomNumberGenerator.GetBytes(size);
            server.AddBinary($"{folder}/seg{i}.ts", segments[i]);
            playlist.Append($"#EXTINF:2.0,\nseg{i}.ts\n");
        }

        playlist.Append("#EXT-X-ENDLIST\n");
        server.AddText(path, playlist.ToString());
        return segments;
    }

    private static byte[] Concat(params byte[][] parts) =>
        parts.SelectMany(part => part).ToArray();
}
