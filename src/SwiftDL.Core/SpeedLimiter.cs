using System.Diagnostics;
using SwiftDL.Core.Models;

namespace SwiftDL.Core;

/// <summary>支持在不重建服务的情况下应用新设置的下载器。</summary>
public interface ISettingsAwareDownloadService
{
    void ApplySettings(AppSettings settings);
}

/// <summary>
/// 进程内共享的令牌桶限速器，限制所有 HTTP 连接的合计下载速度。
/// 以读取到的字节数计费，允许约 1 秒的突发量。
/// </summary>
public sealed class SpeedLimiter
{
    private readonly object _gate = new();
    private long _bytesPerSecond;
    private double _tokens;
    private long _lastTimestamp = Stopwatch.GetTimestamp();

    public SpeedLimiter(long bytesPerSecond = 0) => _bytesPerSecond = Math.Max(0, bytesPerSecond);

    /// <summary>限速值（字节/秒），0 表示不限速。</summary>
    public long BytesPerSecond
    {
        get
        {
            lock (_gate)
            {
                return _bytesPerSecond;
            }
        }
        set
        {
            lock (_gate)
            {
                _bytesPerSecond = Math.Max(0, value);
                _tokens = Math.Min(_tokens, _bytesPerSecond);
                _lastTimestamp = Stopwatch.GetTimestamp();
            }
        }
    }

    /// <summary>
    /// 按读取字节数扣减令牌，超出当前配额时按「缺多少令牌 / 速率」精确等待。
    /// 每 100ms 醒一次重新计算（而不是固定等 1 秒），速度曲线更平滑，多个连接也不会互相抢成锯齿。
    /// </summary>
    public async ValueTask WaitAsync(int bytes, CancellationToken cancellationToken)
    {
        if (bytes <= 0)
        {
            return;
        }

        var wait = Charge(bytes);
        while (wait > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(wait, 0.1)), cancellationToken);
            wait = RemainingWait();
        }
    }

    private double Charge(int bytes)
    {
        lock (_gate)
        {
            if (_bytesPerSecond <= 0)
            {
                return 0;
            }

            Refill();
            _tokens -= bytes;
            return _tokens >= 0 ? 0 : -_tokens / _bytesPerSecond;
        }
    }

    private double RemainingWait()
    {
        lock (_gate)
        {
            if (_bytesPerSecond <= 0)
            {
                return 0;
            }

            Refill();
            return _tokens >= 0 ? 0 : -_tokens / _bytesPerSecond;
        }
    }

    private void Refill()
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
        _lastTimestamp = now;

        if (_bytesPerSecond <= 0)
        {
            return;
        }

        _tokens = Math.Min(_bytesPerSecond, _tokens + elapsed * _bytesPerSecond);
    }
}

/// <summary>对响应流读取计费的 Stream 包装，供 HTTP 下载统一限速。</summary>
internal sealed class ThrottledStream : Stream
{
    private readonly Stream _inner;
    private readonly SpeedLimiter _limiter;

    public ThrottledStream(Stream inner, SpeedLimiter limiter)
    {
        _inner = inner;
        _limiter = limiter;
    }

    public override bool CanRead => _inner.CanRead;

    public override bool CanSeek => _inner.CanSeek;

    public override bool CanWrite => false;

    public override long Length => _inner.Length;

    public override long Position
    {
        get => _inner.Position;
        set => throw new NotSupportedException();
    }

    public override void Flush() => _inner.Flush();

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = _inner.Read(buffer, offset, count);
        Throttle(read);
        return read;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await _inner.ReadAsync(buffer, cancellationToken);
        await ThrottleAsync(read, cancellationToken);
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await _inner.DisposeAsync();
        await base.DisposeAsync();
    }

    private void Throttle(int read)
    {
        if (read > 0)
        {
            _limiter.WaitAsync(read, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        }
    }

    private ValueTask ThrottleAsync(int read, CancellationToken cancellationToken) =>
        read > 0 ? _limiter.WaitAsync(read, cancellationToken) : ValueTask.CompletedTask;
}

/// <summary>把响应内容包成限速流，所有经 HttpClient 读取的字节都会计入全局配额。</summary>
internal sealed class ThrottleHandler : DelegatingHandler
{
    private readonly SpeedLimiter _limiter;

    public ThrottleHandler(HttpMessageHandler innerHandler, SpeedLimiter limiter)
        : base(innerHandler) => _limiter = limiter;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);

        if (response.Content is not { } content)
        {
            return response;
        }

        var stream = await content.ReadAsStreamAsync(cancellationToken);
        var replacement = new StreamContent(new ThrottledStream(stream, _limiter));
        foreach (var (name, values) in content.Headers)
        {
            replacement.Headers.TryAddWithoutValidation(name, values);
        }

        response.Content = replacement;
        return response;
    }
}
