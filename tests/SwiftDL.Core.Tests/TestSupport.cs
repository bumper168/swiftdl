using System.Security.Cryptography;
using SwiftDL.Core.Models;

namespace SwiftDL.Core.Tests;

/// <summary>每个测试独立的临时目录，测试结束自动删除。</summary>
internal sealed class TestDirectory : IDisposable
{
    public TestDirectory()
    {
        Root = Path.Combine(Path.GetTempPath(), "SwiftDL.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string File(string name) => Path.Combine(Root, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // 句柄未及时释放时忽略，交给系统清理临时目录。
        }
    }
}

internal static class TestFiles
{
    public static void CreateRandomFile(string path, int size)
    {
        var data = RandomNumberGenerator.GetBytes(size);
        System.IO.File.WriteAllBytes(path, data);
    }

    public static string Sha256(string path)
    {
        using var stream = System.IO.File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static DownloadTask CreateTask(TestDirectory directory, string url, string fileName)
    {
        var filePath = directory.File(fileName);
        return new DownloadTask
        {
            Url = url,
            FilePath = filePath,
            PartPath = filePath + ".swiftdl"
        };
    }

    public static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 15000, string? message = null)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException(message ?? "等待条件超时");
    }
}
