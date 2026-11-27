using System.Buffers;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace SwiftDL.Core.Media;

/// <summary>媒体分片下载的公共 HTTP 辅助：请求头透传、文本获取、分片落盘、顺序拼接。</summary>
internal static class MediaHttp
{
    private const int BufferSize = 81920;

    /// <summary>读取响应体时的空闲超时：超过该时长没有收到任何数据即视为连接假死。</summary>
    private static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(30);

    public static async Task<string> GetStringAsync(
        HttpClient http,
        Uri uri,
        IReadOnlyDictionary<string, string>? headers,
        CancellationToken cancellationToken)
    {
        using var request = CreateRequest(uri, headers);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    /// <summary>下载一个分片到文件；带 byte range 与 AES-128 解密。返回实际写入字节数。</summary>
    public static async Task<long> DownloadToFileAsync(
        HttpClient http,
        Uri uri,
        string filePath,
        IReadOnlyDictionary<string, string>? headers,
        long? byteOffset,
        long? byteLength,
        byte[]? aesKey,
        byte[]? iv,
        CancellationToken cancellationToken,
        TimeSpan? idleTimeout = null)
    {
        var timeout = idleTimeout ?? DefaultIdleTimeout;

        using var request = CreateRequest(uri, headers);
        if (byteLength is > 0 && byteOffset is not null)
        {
            request.Headers.Range = new RangeHeaderValue(byteOffset, byteOffset + byteLength - 1);
        }

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);

        if (aesKey is not null)
        {
            using var encrypted = new MemoryStream();
            var chunk = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                while (true)
                {
                    var read = await ReadWithIdleTimeoutAsync(source, chunk, timeout, cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    await encrypted.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }

            var plain = DecryptAes128(encrypted.ToArray(), aesKey, iv);
            await File.WriteAllBytesAsync(filePath, plain, cancellationToken);
            return plain.Length;
        }

        var written = 0L;
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            await using var target = new FileStream(
                filePath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            while (true)
            {
                var read = await ReadWithIdleTimeoutAsync(source, buffer, timeout, cancellationToken);
                if (read == 0)
                {
                    break;
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                written += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return written;
    }

    /// <summary>带空闲超时的读取：超时未收到数据时抛出 TimeoutException，避免代理假死时任务永久挂起。</summary>
    private static async ValueTask<int> ReadWithIdleTimeoutAsync(
        Stream source,
        byte[] buffer,
        TimeSpan idleTimeout,
        CancellationToken cancellationToken)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        idle.CancelAfter(idleTimeout);

        try
        {
            return await source.ReadAsync(buffer.AsMemory(0, BufferSize), idle.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"媒体下载连续 {idleTimeout.TotalSeconds:0} 秒未收到数据，连接可能已中断");
        }
    }

    /// <summary>按给定顺序把分片文件拼接到输出文件，返回总字节数。</summary>
    public static async Task<long> ConcatAsync(
        IReadOnlyList<string> sourceFiles,
        string outputPath,
        CancellationToken cancellationToken)
    {
        var total = 0L;
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            await using var output = new FileStream(
                outputPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            foreach (var file in sourceFiles)
            {
                await using var input = new FileStream(
                    file,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    BufferSize,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);

                while (true)
                {
                    var read = await input.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    total += read;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return total;
    }

    public static byte[] DecryptAes128(byte[] encrypted, byte[] key, byte[]? iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptCbc(encrypted, iv ?? new byte[16], PaddingMode.PKCS7);
    }

    /// <summary>按分片序号生成 AES-128 默认 IV（16 字节大端）。</summary>
    public static byte[] IvFromSequence(long sequence)
    {
        var iv = new byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(iv.AsSpan(8), sequence);
        return iv;
    }

    private static HttpRequestMessage CreateRequest(Uri uri, IReadOnlyDictionary<string, string>? headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (headers is not null)
        {
            foreach (var (name, value) in headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        if (!request.Headers.Contains("User-Agent"))
        {
            request.Headers.TryAddWithoutValidation("User-Agent", RequestHeaderPolicy.DefaultUserAgent);
        }

        return request;
    }
}
