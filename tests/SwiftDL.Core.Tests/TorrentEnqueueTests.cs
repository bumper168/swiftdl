using System.Security.Cryptography;
using System.Text;
using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Core.Tests;

public sealed class TorrentEnqueueTests
{
    private const string MagnetWithName =
        "magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=Ubuntu%20ISO&tr=udp%3A%2F%2Ftracker.example%3A80";

    [Fact]
    public void EnqueueMagnet_UsesDisplayNameAsSaveDirectory()
    {
        using var directory = new TestDirectory();
        using var manager = CreateManager(directory);

        var task = manager.Enqueue(MagnetWithName);

        Assert.Equal(Path.Combine(directory.Root, "Ubuntu ISO"), task.FilePath);
        Assert.Equal("Ubuntu ISO", task.FileName);
        Assert.Equal(string.Empty, task.PartPath);
        Assert.Equal(DownloadStatus.Queued, task.Status);
        Assert.StartsWith("magnet:?", task.Url);

        manager.Cancel(task.Id);
    }

    [Fact]
    public void EnqueueMagnetWithoutName_UsesInfoHashPrefix()
    {
        using var directory = new TestDirectory();
        using var manager = CreateManager(directory);

        var task = manager.Enqueue("magnet:?xt=urn:btih:fedcba9876543210fedcba9876543210fedcba98");

        Assert.Equal(Path.Combine(directory.Root, "torrent-fedcba98"), task.FilePath);

        manager.Cancel(task.Id);
    }

    [Fact]
    public void CancelMagnetTask_DeletesDownloadDirectoryAndMetadata()
    {
        using var directory = new TestDirectory();
        using var manager = CreateManager(directory);

        var task = manager.Enqueue(MagnetWithName);
        Directory.CreateDirectory(task.FilePath);
        File.WriteAllText(Path.Combine(task.FilePath, "partial.bin"), "data");

        var metadata = TorrentDownloadService.GetMetadataPath(task.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(metadata)!);
        File.WriteAllText(metadata, "dummy");

        manager.Cancel(task.Id);

        Assert.Equal(DownloadStatus.Canceled, task.Status);
        Assert.False(Directory.Exists(task.FilePath));
        Assert.False(File.Exists(metadata));
    }

    [Fact]
    public void Enqueue_RejectsUnsupportedScheme()
    {
        using var directory = new TestDirectory();
        using var manager = CreateManager(directory);

        Assert.Throws<ArgumentException>(() => manager.Enqueue("ftp://example.com/file.bin"));
    }

    [Fact]
    public void EnqueueTorrentFile_UsesTorrentNameAsDirectory()
    {
        using var directory = new TestDirectory();
        using var manager = CreateManager(directory);

        var torrentFile = directory.File("sample.torrent");
        File.WriteAllBytes(torrentFile, CreateSingleFileTorrent("Sample Data", 1024));

        var task = manager.EnqueueTorrentFile(torrentFile);

        Assert.Equal(Path.Combine(directory.Root, "Sample Data"), task.FilePath);
        Assert.Equal(string.Empty, task.PartPath);
        Assert.Equal(Path.GetFullPath(torrentFile), task.Url);
        Assert.Equal(DownloadStatus.Queued, task.Status);

        manager.Cancel(task.Id);
    }

    [Fact]
    public void EnqueueTorrentFile_UsesRequestedDirectory()
    {
        using var directory = new TestDirectory();
        using var manager = CreateManager(directory);

        var torrentFile = directory.File("sample.torrent");
        File.WriteAllBytes(torrentFile, CreateSingleFileTorrent("Sample Data", 1024));

        var target = Path.Combine(directory.Root, "custom", "target");
        var task = manager.EnqueueTorrentFile(torrentFile, target);

        Assert.Equal(Path.GetFullPath(target), task.FilePath);
        Assert.True(Directory.Exists(target));

        manager.Cancel(task.Id);
    }

    /// <summary>手工构造单文件种子（bencode），用于本地 .torrent 入队测试。</summary>
    private static byte[] CreateSingleFileTorrent(string name, int size)
    {
        const int pieceLength = 16384;
        var data = new byte[size];
        Random.Shared.NextBytes(data);

        var pieces = new List<byte>();
        for (var offset = 0; offset < data.Length; offset += pieceLength)
        {
            pieces.AddRange(SHA1.HashData(data.AsSpan(offset, Math.Min(pieceLength, data.Length - offset))));
        }

        var pieceBytes = pieces.ToArray();
        var info = new MemoryStream();
        Append(info, $"d6:lengthi{size}e4:name{Encoding.UTF8.GetByteCount(name)}:{name}");
        Append(info, $"12:piece lengthi{pieceLength}e6:pieces{pieceBytes.Length}:");
        info.Write(pieceBytes);
        Append(info, "e");

        const string announce = "http://127.0.0.1:1/announce";
        var torrent = new MemoryStream();
        Append(torrent, $"d8:announce{Encoding.UTF8.GetByteCount(announce)}:{announce}4:info");
        torrent.Write(info.ToArray());
        Append(torrent, "e");
        return torrent.ToArray();
    }

    private static void Append(Stream stream, string value)
    {
        stream.Write(Encoding.UTF8.GetBytes(value));
    }

    private static DownloadManager CreateManager(TestDirectory directory)
    {
        var store = new DownloadStore(directory.File("swiftdl.db"));
        return new DownloadManager(
            new NoopDownloadService(),
            store,
            new AppSettings { SaveDirectory = directory.Root, MaxConcurrentTasks = 1 });
    }

    private sealed class NoopDownloadService : IDownloadService
    {
        public Task DownloadAsync(
            DownloadTask task,
            IProgress<DownloadProgress>? progress,
            CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
