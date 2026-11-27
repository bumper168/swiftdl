using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SwiftDL.Core.Tests;

/// <summary>
/// 内存静态文件服务器（TcpListener 手写 HTTP），用于 HLS/DASH 测试：
/// 按请求路径返回预置的播放列表与分片数据，无需管理员权限。
/// </summary>
internal sealed class MediaTestServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly ConcurrentDictionary<string, (byte[] Data, string ContentType)> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (long Length, string ContentType)> _stalls = new(StringComparer.OrdinalIgnoreCase);
    private int _requestCount;

    public MediaTestServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        BaseUrl = $"http://127.0.0.1:{port}";
        _acceptLoop = AcceptLoopAsync(_cts.Token);
    }

    public string BaseUrl { get; }

    public int RequestCount => Volatile.Read(ref _requestCount);

    public void AddText(string path, string text, string contentType = "application/vnd.apple.mpegurl")
    {
        _files[path] = (Encoding.UTF8.GetBytes(text), contentType);
    }

    public void AddBinary(string path, byte[] data, string contentType = "application/octet-stream")
    {
        _files[path] = (data, contentType);
    }

    /// <summary>注册一个假死端点：只返回响应头（含 Content-Length），之后不再发送任何数据。</summary>
    public void AddStall(string path, long declaredLength, string contentType = "video/mp4")
    {
        _stalls[path] = (declaredLength, contentType);
    }

    public string UrlFor(string path) => BaseUrl + path;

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

                var requestLine = await ReadRequestLineAsync(stream, cancellationToken);
                if (requestLine is null)
                {
                    return;
                }

                Interlocked.Increment(ref _requestCount);

                var parts = requestLine.Split(' ');
                if (parts.Length < 2)
                {
                    await WriteTextAsync(stream, "HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", cancellationToken);
                    return;
                }

                var path = parts[1];
                var query = path.IndexOf('?');
                if (query >= 0)
                {
                    path = path[..query];
                }

                if (!_files.TryGetValue(path, out var file))
                {
                    if (_stalls.TryGetValue(path, out var stall))
                    {
                        var stallHead = new StringBuilder();
                        stallHead.Append("HTTP/1.1 200 OK\r\n");
                        stallHead.Append($"Content-Type: {stall.ContentType}\r\n");
                        stallHead.Append($"Content-Length: {stall.Length}\r\n");
                        stallHead.Append("Connection: close\r\n\r\n");
                        await WriteTextAsync(stream, stallHead.ToString(), cancellationToken);

                        // 保持连接但不发送数据，模拟代理/网络假死。
                        await Task.Delay(TimeSpan.FromSeconds(60), cancellationToken);
                        return;
                    }

                    await WriteTextAsync(stream, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", cancellationToken);
                    return;
                }

                var head = new StringBuilder();
                head.Append("HTTP/1.1 200 OK\r\n");
                head.Append($"Content-Type: {file.ContentType}\r\n");
                head.Append($"Content-Length: {file.Data.Length}\r\n");
                head.Append("Connection: close\r\n\r\n");
                await WriteTextAsync(stream, head.ToString(), cancellationToken);
                await stream.WriteAsync(file.Data, cancellationToken);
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

    private static async Task<string?> ReadRequestLineAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var buffer = new byte[1024];

        while (builder.Length < 8192)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                return builder.Length > 0 ? builder.ToString() : null;
            }

            builder.Append(Encoding.ASCII.GetString(buffer, 0, read));
            var text = builder.ToString();
            var lineEnd = text.IndexOf("\r\n", StringComparison.Ordinal);
            if (lineEnd >= 0)
            {
                return text[..lineEnd];
            }
        }

        return builder.ToString();
    }

    private static Task WriteTextAsync(NetworkStream stream, string text, CancellationToken cancellationToken) =>
        stream.WriteAsync(Encoding.ASCII.GetBytes(text), cancellationToken).AsTask();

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
