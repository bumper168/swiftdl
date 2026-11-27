using System.Security.Cryptography;
using System.Text;
using SwiftDL.Core.Models;

namespace SwiftDL.Core.Tests;

/// <summary>BT 做种开关：种子完成后按设置继续做种，关闭开关时立即停止。</summary>
public sealed class TorrentSeedingTests
{
    private const int PieceLength = 16384;
    private const string FileName = "seed.bin";

    [Fact]
    public async Task SeedSwitch_KeepsSeedingUntilDisabled()
    {
        using var directory = new TestDirectory();
        var data = RandomNumberGenerator.GetBytes(64 * 1024);

        // 单文件种子直接保存到 SavePath 下；先放好完整数据，启动后校验即完成。
        var savePath = directory.File("data");
        Directory.CreateDirectory(savePath);
        File.WriteAllBytes(Path.Combine(savePath, FileName), data);

        var (magnet, torrentBytes) = CreateSingleFileTorrent(FileName, data);
        var task = new DownloadTask { Url = magnet, FilePath = savePath };
        var metadataPath = TorrentDownloadService.GetMetadataPath(task.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(metadataPath)!);
        File.WriteAllBytes(metadataPath, torrentBytes);

        var settings = new AppSettings { SaveDirectory = directory.Root, SeedAfterDownload = true };
        var service = new TorrentDownloadService(settings);
        var states = new List<bool>();
        service.SeedingChanged += (_, changed) => states.Add(changed.IsSeeding);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await service.DownloadAsync(task, null, cts.Token);

            Assert.Equal(data.Length, task.TotalBytes);
            Assert.True(task.IsSeeding);
            Assert.Equal(new[] { true }, states);

            // 关闭做种开关后应立即停止现有做种。
            settings.SeedAfterDownload = false;
            service.ApplySettings(settings);

            await TestFiles.WaitUntilAsync(() => !task.IsSeeding, 5000, "做种未停止");
            await TestFiles.WaitUntilAsync(() => states.Count == 2 && !states[1], 5000, "未收到停止做种事件");
        }
        finally
        {
            service.StopAllSeeding();
            service.Dispose();
            File.Delete(metadataPath);
        }
    }

    /// <summary>手工构造单文件种子（bencode），避免测试依赖外部创建工具。</summary>
    private static (string Magnet, byte[] TorrentBytes) CreateSingleFileTorrent(string name, byte[] data)
    {
        var pieces = new List<byte>();
        for (var offset = 0; offset < data.Length; offset += PieceLength)
        {
            pieces.AddRange(SHA1.HashData(data.AsSpan(offset, Math.Min(PieceLength, data.Length - offset))));
        }

        var pieceBytes = pieces.ToArray();
        var info = new MemoryStream();
        Append(info, $"d6:lengthi{data.Length}e4:name{Encoding.UTF8.GetByteCount(name)}:{name}");
        Append(info, $"12:piece lengthi{PieceLength}e6:pieces{pieceBytes.Length}:");
        info.Write(pieceBytes);
        Append(info, "e");

        var infoBytes = info.ToArray();
        var infoHash = SHA1.HashData(infoBytes);

        const string announce = "http://127.0.0.1:1/announce";
        var torrent = new MemoryStream();
        Append(torrent, $"d8:announce{Encoding.UTF8.GetByteCount(announce)}:{announce}4:info");
        torrent.Write(infoBytes);
        Append(torrent, "e");

        var magnet = $"magnet:?xt=urn:btih:{Convert.ToHexString(infoHash).ToLowerInvariant()}";
        return (magnet, torrent.ToArray());
    }

    private static void Append(Stream stream, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        stream.Write(bytes);
    }
}
