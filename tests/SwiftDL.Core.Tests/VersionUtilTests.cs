using SwiftDL.Core.Updates;

namespace SwiftDL.Core.Tests;

public sealed class VersionUtilTests
{
    [Theory]
    [InlineData("0.6.0", "0.5.0", 1)]
    [InlineData("0.5.0", "0.6.0", -1)]
    [InlineData("v0.6.0", "0.6.0", 0)]
    [InlineData("1.0", "0.9.9", 1)]
    [InlineData("0.6.0.0", "0.6.0", 0)]
    [InlineData("1.2.10", "1.2.9", 1)]
    [InlineData("", "0.1.0", -1)]
    [InlineData("0.6.0-beta.2", "0.6.0", 0)]
    public void ComparesVersions(string left, string right, int expectedSign)
    {
        var result = Math.Sign(VersionUtil.Compare(left, right));
        Assert.Equal(expectedSign, result);
    }

    [Fact]
    public void SelectAssetPrefersInstaller()
    {
        var release = new UpdateRelease(
            "0.6.0",
            "v0.6.0",
            "0.6.0",
            "notes",
            "https://github.com/bumper168/swiftdl/releases/tag/v0.6.0",
            null,
            [
                new UpdateAsset("SwiftDL-0.6.0-win-x64.zip", "https://example.com/a.zip", 100),
                new UpdateAsset("SwiftDL-Setup-0.6.0.exe", "https://example.com/a.exe", 100)
            ]);

        Assert.Equal("SwiftDL-Setup-0.6.0.exe", UpdateChecker.SelectAsset(release)?.Name);
    }

    [Fact]
    public void SelectAssetFallsBackToZip()
    {
        var release = new UpdateRelease(
            "0.6.0",
            "v0.6.0",
            "0.6.0",
            "notes",
            "https://github.com/bumper168/swiftdl/releases/tag/v0.6.0",
            null,
            [new UpdateAsset("SwiftDL-0.6.0-win-x64.zip", "https://example.com/a.zip", 100)]);

        Assert.Equal("SwiftDL-0.6.0-win-x64.zip", UpdateChecker.SelectAsset(release)?.Name);
    }
}
