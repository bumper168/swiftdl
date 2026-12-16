using SwiftDL.Core.Scheduling;

namespace SwiftDL.Core.Tests;

public sealed class VolumeGateTests
{
    /// <summary>把盘符映射成给定的物理磁盘号，测试里不碰真实系统。</summary>
    private static VolumeGate Gate(int capacity, params (string Root, int Disk)[] disks)
    {
        return new VolumeGate(_ => capacity, root =>
        {
            foreach (var (root0, disk) in disks)
            {
                if (root.Equals(root0, StringComparison.OrdinalIgnoreCase))
                {
                    return disk;
                }
            }

            return null;
        });
    }

    [Fact]
    public void SameVolumeTakesTurns()
    {
        var gate = Gate(1, (@"C:\", 0), (@"D:\", 1));

        var first = gate.Enter(@"C:\downloads\a.zip");
        Assert.NotNull(first);
        Assert.False(gate.HasCapacity(@"C:\downloads\b.zip"));
        Assert.Null(gate.Enter(@"C:\other\c.zip"));

        // 换到别的盘不受影响。
        Assert.True(gate.HasCapacity(@"D:\downloads\a.zip"));

        first!.Dispose();
        Assert.True(gate.HasCapacity(@"C:\downloads\b.zip"));
        Assert.NotNull(gate.Enter(@"C:\downloads\b.zip"));
    }

    [Fact]
    public void SamePhysicalDiskSharesOneQuota()
    {
        // 一块盘分了 C、D 两个卷：盘符不同，但必须共用一份额度。
        var gate = Gate(1, (@"C:\", 0), (@"D:\", 0));

        var c = gate.Enter(@"C:\downloads\a.zip");
        Assert.NotNull(c);
        Assert.False(gate.HasCapacity(@"D:\downloads\b.zip"));
        Assert.Null(gate.Enter(@"D:\downloads\b.zip"));

        c!.Dispose();
        Assert.True(gate.HasCapacity(@"D:\downloads\b.zip"));
    }

    [Fact]
    public void CapacityTwoAllowsTwoAtOnce()
    {
        var gate = Gate(2, (@"C:\", 0));

        var a = gate.Enter(@"C:\a\1.zip");
        var b = gate.Enter(@"C:\a\2.zip");
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.False(gate.HasCapacity(@"C:\a\3.zip"));

        a!.Dispose();
        Assert.True(gate.HasCapacity(@"C:\a\3.zip"));
    }

    [Fact]
    public void DifferentDisksAreIndependent()
    {
        var gate = Gate(1, (@"C:\", 0), (@"D:\", 1));

        var c = gate.Enter(@"C:\x\a.zip");
        var d = gate.Enter(@"D:\x\a.zip");
        Assert.NotNull(c);
        Assert.NotNull(d);

        Assert.Equal(1, gate.State(@"C:\x\a.zip").Active);
        Assert.Equal(1, gate.State(@"D:\x\a.zip").Active);
    }

    [Fact]
    public void ReleaseIsIdempotent()
    {
        var gate = Gate(1, (@"C:\", 0));
        var lease = gate.Enter(@"C:\x\a.zip")!;

        lease.Dispose();
        lease.Dispose();

        Assert.Equal(0, gate.State(@"C:\x\a.zip").Active);
        Assert.True(gate.HasCapacity(@"C:\x\a.zip"));
    }

    [Fact]
    public void UnknownDiskFallsBackToVolumeRoot()
    {
        // 查不到磁盘号：只能按卷根算，一个卷一份额度。
        var gate = Gate(1);

        var c = gate.Enter(@"C:\x\a.zip");
        var d = gate.Enter(@"D:\x\a.zip");
        Assert.NotNull(c);
        Assert.NotNull(d);
    }

    [Theory]
    [InlineData(@"C:\downloads\a.zip", @"C:\")]
    [InlineData(@"D:\a.zip", @"D:\")]
    [InlineData(@"C:\a\b\c\d.zip", @"C:\")]
    public void RootOfFindsTheVolume(string path, string expected)
    {
        Assert.Equal(expected, VolumeGate.RootOf(path));
    }

    [Fact]
    public void BadPathDoesNotThrow()
    {
        var gate = Gate(1);

        // 非法路径拿不到卷根，就不限流，但绝不能抛异常。
        Assert.True(gate.HasCapacity(string.Empty));
        Assert.True(gate.HasCapacity("::::"));
    }
}