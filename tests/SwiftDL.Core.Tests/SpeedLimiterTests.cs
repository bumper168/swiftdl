using System.Diagnostics;
using SwiftDL.Core.Models;

namespace SwiftDL.Core.Tests;

public sealed class SpeedLimiterTests
{
    [Fact]
    public async Task Unlimited_DoesNotDelay()
    {
        var limiter = new SpeedLimiter(0);
        var watch = Stopwatch.StartNew();

        await limiter.WaitAsync(8 * 1024 * 1024, CancellationToken.None);

        Assert.True(watch.ElapsedMilliseconds < 200, $"不限速时不应等待，实际 {watch.ElapsedMilliseconds}ms");
    }

    [Fact]
    public async Task Limited_WaitsForQuota()
    {
        var limiter = new SpeedLimiter(100_000);
        var watch = Stopwatch.StartNew();

        // 初始令牌为 0，读取 50KB 需要约 0.5 秒。
        await limiter.WaitAsync(50_000, CancellationToken.None);

        Assert.True(watch.ElapsedMilliseconds >= 300, $"限速 100KB/s 时读取 50KB 应等待，实际 {watch.ElapsedMilliseconds}ms");
        Assert.True(watch.ElapsedMilliseconds < 3000, $"等待时间异常：{watch.ElapsedMilliseconds}ms");
    }

    [Fact]
    public async Task ChangingLimitToZero_ReleasesWaiter()
    {
        var limiter = new SpeedLimiter(1000);
        var waitTask = limiter.WaitAsync(100_000, CancellationToken.None).AsTask();

        await Task.Delay(100);
        limiter.BytesPerSecond = 0;

        var completed = await Task.WhenAny(waitTask, Task.Delay(3000));
        Assert.Same(waitTask, completed);
        await waitTask;
    }

    [Fact]
    public void Normalize_ClampsNegativeSpeedLimit()
    {
        var settings = new AppSettings { SpeedLimitKBps = -5, UploadLimitKBps = -8 };
        settings.Normalize();

        Assert.Equal(0, settings.SpeedLimitKBps);
        Assert.Equal(0, settings.UploadLimitKBps);
    }
}
