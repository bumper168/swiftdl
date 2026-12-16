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

    [Fact]
    public void SelectAssetSkipsAssetsForOtherPlatforms()
    {
        var release = new UpdateRelease(
            "0.7.0",
            "v0.7.0",
            "0.7.0",
            "notes",
            "https://github.com/bumper168/swiftdl/releases/tag/v0.7.0",
            null,
            [
                new UpdateAsset("SwiftDL-0.7.0-macos-arm64.zip", "https://example.com/mac.zip", 100),
                new UpdateAsset("SwiftDL-0.7.0-linux-x64.tar.gz", "https://example.com/linux.tar.gz", 100),
                new UpdateAsset("SwiftDL-0.7.0-win-x64.zip", "https://example.com/win.zip", 100)
            ]);

        Assert.Equal("SwiftDL-0.7.0-win-x64.zip", UpdateChecker.SelectAsset(release)?.Name);
    }

    [Fact]
    public void SelectAssetReturnsNull_WhenOnlyOtherPlatformsPublished()
    {
        var release = new UpdateRelease(
            "0.7.0",
            "v0.7.0",
            "0.7.0",
            "notes",
            "https://github.com/bumper168/swiftdl/releases/tag/v0.7.0",
            null,
            [
                new UpdateAsset("SwiftDL-0.7.0-macos-arm64.zip", "https://example.com/mac.zip", 100),
                new UpdateAsset("SwiftDL-0.7.0-linux-x64.tar.gz", "https://example.com/linux.tar.gz", 100)
            ]);

        Assert.Null(UpdateChecker.SelectAsset(release));
    }

    [Fact]
    public void SelectAssetIgnoresSignatureFiles()
    {
        var release = new UpdateRelease(
            "0.6.7",
            "v0.6.7",
            "0.6.7",
            "notes",
            "https://github.com/bumper168/swiftdl/releases/tag/v0.6.7",
            null,
            [
                new UpdateAsset("SwiftDL-0.6.7-win-x64.zip.sig", "https://example.com/win.zip.sig", 88),
                new UpdateAsset("SwiftDL-0.6.7-win-x64.zip", "https://example.com/win.zip", 100)
            ]);

        Assert.Equal("SwiftDL-0.6.7-win-x64.zip", UpdateChecker.SelectAsset(release)?.Name);
    }
}
