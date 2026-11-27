using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SwiftDL.Core.Tests;

/// <summary>
/// 极简 HTTP 服务器，用 TcpListener 手写实现，便于在单元测试中模拟
/// 206 分段响应、忽略 Range、限速、ETag 等服务器行为（无需管理员权限）。
/// </summary>
internal sealed class RangeTestServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private long _bytesServed;
    private int _rangeRequests;

    public RangeTestServer(string filePath)
    {
        FilePath = filePath;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        Url = $"http://127.0.0.1:{port}/{Path.GetFileName(filePath)}";
        _acceptLoop = AcceptLoopAsync(_cts.Token);
    }

    public string FilePath { get; }

    public string Url { get; }

    /// <summary>false 时忽略 Range，始终返回 200 完整响应。</summary>
    public bool SupportsRange { get; set; } = true;

    /// <summary>每连接限速（字节/秒），0 表示不限速。</summary>
    public int RateBytesPerSecond { get; set; }

    public long BytesServed => Interlocked.Read(ref _bytesServed);

    public int RangeRequestCount => Volatile.Read(ref _rangeRequests);

    public void ResetCounters()
    {
        Interlocked.Exchange(ref _bytesServed, 0);
        Volatile.Write(ref _rangeRequests, 0);
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(cancellationToken);
                _ = Task.Run(() => HandleAsync(client, cancellationToken), CancellationToken.None);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常停止。
        }
        catch (ObjectDisposedException)
        {
            // 监听器已关闭。
        }
        catch (SocketException)
        {
            // 停止过程中连接被中断。
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                await using var stream = client.GetStream();

                var headerText = await ReadHeadersAsync(stream, cancellationToken);
                if (headerText is null)
                {
                    return;
                }

                var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                var requestParts = lines.Length > 0 ? lines[0].Split(' ') : [];
                if (requestParts.Length < 2 || requestParts[0] != "GET")
                {
                    await WriteTextAsync(stream, "HTTP/1.1 405 Method Not Allowed\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", cancellationToken);
                    return;
                }

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in lines.Skip(1))
                {
                    var separator = line.IndexOf(':');
                    if (separator > 0)
                    {
                        headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
                    }
                }

                var info = new FileInfo(FilePath);
                if (!info.Exists)
                {
                    await WriteTextAsync(stream, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", cancellationToken);
                    return;
                }

                var total = info.Length;
                var etag = $"\"{total}-{info.LastWriteTimeUtc.Ticks}\"";

                long start = 0;
                long end = total - 1;
                var partial = false;

                if (SupportsRange &&
                    headers.TryGetValue("Range", out var rangeValue) &&
                    TryParseRange(rangeValue, total, out var rangeStart, out var rangeEnd))
                {
                    // If-Range 与当前 ETag 不一致时说明资源已变化，退回完整响应。
                    var validatorMatches = !headers.TryGetValue("If-Range", out var ifRange) || ifRange == etag;
                    if (validatorMatches)
                    {
                        if (rangeStart >= total)
                        {
                            await WriteTextAsync(
                                stream,
                                $"HTTP/1.1 416 Requested Range Not Satisfiable\r\nContent-Range: bytes */{total}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
                                cancellationToken);
                            return;
                        }

                        start = rangeStart;
                        end = rangeEnd;
                        partial = true;
                        Interlocked.Increment(ref _rangeRequests);
                    }
                }

                var length = Math.Max(0, end - start + 1);
                var head = new StringBuilder();
                head.Append(partial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
                head.Append("Content-Type: application/octet-stream\r\n");
                head.Append($"Content-Length: {length}\r\n");
                head.Append("Accept-Ranges: bytes\r\n");
                head.Append($"ETag: {etag}\r\n");
                if (partial)
                {
                    head.Append($"Content-Range: bytes {start}-{end}/{total}\r\n");
                }

                head.Append("Connection: close\r\n\r\n");
                await WriteTextAsync(stream, head.ToString(), cancellationToken);

                if (length == 0)
                {
                    return;
                }

                await using var file = new FileStream(
                    FilePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite,
                    64 * 1024,
                    FileOptions.Asynchronous);
                file.Seek(start, SeekOrigin.Begin);

                var buffer = new byte[64 * 1024];
                var remaining = length;
                while (remaining > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var read = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    Interlocked.Add(ref _bytesServed, read);
                    remaining -= read;

                    if (RateBytesPerSecond > 0)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(read * 1000.0 / RateBytesPerSecond), cancellationToken);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // 客户端断开或测试结束。
            }
            catch (IOException)
            {
                // 客户端主动取消下载时会中断连接。
            }
            catch (SocketException)
            {
                // 同上。
            }
            catch (ObjectDisposedException)
            {
                // 同上。
            }
        }
    }

    private static async Task<string?> ReadHeadersAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var buffer = new byte[4096];

        while (builder.Length < 65536)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                return builder.Length > 0 ? builder.ToString() : null;
            }

            builder.Append(Encoding.ASCII.GetString(buffer, 0, read));
            if (builder.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                return builder.ToString();
            }
        }

        return builder.ToString();
    }

    private static Task WriteTextAsync(NetworkStream stream, string text, CancellationToken cancellationToken) =>
        stream.WriteAsync(Encoding.ASCII.GetBytes(text), cancellationToken).AsTask();

    private static bool TryParseRange(string value, long total, out long start, out long end)
    {
        start = 0;
        end = total - 1;

        if (!value.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var spec = value["bytes=".Length..].Split(',')[0].Trim();
        var dash = spec.IndexOf('-');
        if (dash < 0)
        {
            return false;
        }

        var from = spec[..dash];
        var to = spec[(dash + 1)..];

        if (from.Length == 0)
        {
            if (!long.TryParse(to, out var suffix))
            {
                return false;
            }

            start = Math.Max(0, total - suffix);
            end = total - 1;
            return true;
        }

        if (!long.TryParse(from, out start))
        {
            return false;
        }

        if (to.Length > 0 && long.TryParse(to, out var parsedEnd))
        {
            end = Math.Min(parsedEnd, total - 1);
        }

        return true;
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();

        try
        {
            await _acceptLoop;
        }
        catch (Exception)
        {
            // 停止过程中的异常忽略。
        }

        _cts.Dispose();
    }
}
