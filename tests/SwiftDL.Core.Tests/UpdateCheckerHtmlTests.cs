using SwiftDL.Core.Updates;
using Xunit;

namespace SwiftDL.Core.Tests;

public sealed class UpdateCheckerHtmlTests
{
    [Fact]
    public void ParseAssetsFromHtml_ExtractsReleaseAssets_AndDeduplicates()
    {
        const string html = """
            <a href="/bumper168/swiftdl/releases/download/v0.6.1/SwiftDL-0.6.1-win-x64.zip" rel="nofollow">zip</a>
            <a href="/bumper168/swiftdl/releases/download/v0.6.1/SwiftDL-0.6.1-win-x64.zip">same</a>
            <a href="/bumper168/swiftdl/releases/download/v0.6.1/SwiftDL-Setup-0.6.1.exe">setup</a>
            <a href="/bumper168/swiftdl/archive/refs/tags/v0.6.1.zip">source</a>
            """;

        var assets = UpdateChecker.ParseAssetsFromHtml(html);

        Assert.Equal(2, assets.Count);
        Assert.Equal("SwiftDL-0.6.1-win-x64.zip", assets[0].Name);
        Assert.Equal(
            "https://github.com/bumper168/swiftdl/releases/download/v0.6.1/SwiftDL-0.6.1-win-x64.zip",
            assets[0].Url);
        Assert.Equal("SwiftDL-Setup-0.6.1.exe", assets[1].Name);
        Assert.All(assets, asset => Assert.Equal(0, asset.Size));
    }

    [Fact]
    public void ParseAssetsFromHtml_HandlesEncodedFileName()
    {
        const string html = """
            <a href="/bumper168/swiftdl/releases/download/v0.6.1/SwiftDL%20%E5%AE%89%E8%A3%85%E5%8C%85.zip">x</a>
            """;

        var assets = UpdateChecker.ParseAssetsFromHtml(html);

        var single = Assert.Single(assets);
        Assert.Equal("SwiftDL 安装包.zip", single.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<html><body>no assets here</body></html>")]
    public void ParseAssetsFromHtml_ReturnsEmpty_WhenNoReleaseLinks(string? html)
    {
        Assert.Empty(UpdateChecker.ParseAssetsFromHtml(html));
    }

    [Fact]
    public void SelectAsset_PrefersZipFromHtmlFallback()
    {
        const string html = """
            <a href="/bumper168/swiftdl/releases/download/v0.6.1/SwiftDL-0.6.1-win-x64.zip">x</a>
            """;

        var release = new UpdateRelease(
            "0.6.1",
            "v0.6.1",
            "v0.6.1",
            string.Empty,
            "https://github.com/bumper168/swiftdl/releases/tag/v0.6.1",
            null,
            UpdateChecker.ParseAssetsFromHtml(html));

        var asset = UpdateChecker.SelectAsset(release);

        Assert.NotNull(asset);
        Assert.Equal("SwiftDL-0.6.1-win-x64.zip", asset!.Name);
    }
}
