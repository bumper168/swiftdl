namespace SwiftDL.Core.Tests;

public sealed class SegmentPlannerTests
{
    private const long Mb = 1024L * 1024L;

    [Fact]
    public void PlanSegments_CoversWholeFileWithoutGaps()
    {
        const long total = 100 * Mb;

        var segments = HttpDownloadService.PlanSegments("task", total, 8);

        Assert.Equal(0, segments[0].Start);
        Assert.Equal(total - 1, segments[^1].End);
        Assert.Equal(total, segments.Sum(segment => segment.Length));
        Assert.Equal(Enumerable.Range(0, segments.Count), segments.Select(segment => segment.Index));

        for (var i = 1; i < segments.Count; i++)
        {
            Assert.Equal(segments[i - 1].End + 1, segments[i].Start);
        }
    }

    [Fact]
    public void PlanSegments_UsesTotalDividedByConnectionsTimesFour()
    {
        const long total = 100 * Mb;

        var segments = HttpDownloadService.PlanSegments("task", total, 8);

        // 100MB / (8 * 4) ≈ 3.125MB，未触及上下限。
        Assert.Equal(32, segments.Count);
        Assert.All(segments[..^1], segment => Assert.Equal(3200 * 1024, segment.Length));
    }

    [Fact]
    public void PlanSegments_ClampsChunkToMinimumOneMegabyte()
    {
        var segments = HttpDownloadService.PlanSegments("task", 2 * Mb, 8);

        Assert.Equal(2, segments.Count);
        Assert.All(segments, segment => Assert.Equal(Mb, segment.Length));
    }

    [Fact]
    public void PlanSegments_ClampsChunkToMaximumSixteenMegabytes()
    {
        const long total = 4096 * Mb;

        var segments = HttpDownloadService.PlanSegments("task", total, 32);

        Assert.Equal(256, segments.Count);
        Assert.All(segments, segment => Assert.Equal(16 * Mb, segment.Length));
        Assert.Equal(total, segments.Sum(segment => segment.Length));
    }

    [Fact]
    public void PlanSegments_HandlesRemainderTail()
    {
        const long total = 10 * Mb;

        var segments = HttpDownloadService.PlanSegments("task", total, 2);

        // 10MB / (2 * 4) = 1.25MB，共 8 段，最后一段为余数。
        Assert.Equal(8, segments.Count);
        Assert.Equal(total, segments.Sum(segment => segment.Length));
        Assert.Equal(total - 1, segments[^1].End);
    }
}
