using SwiftDL.Core.Updates;

namespace SwiftDL.Core.Tests;

public sealed class UpdateTrustTests
{
    [Theory]
    [InlineData("https://github.com/bumper168/swiftdl/releases/download/v1/a.zip", true)]
    [InlineData("https://objects.githubusercontent.com/x/a.zip", true)]
    [InlineData("https://release-assets.githubusercontent.com/x/a.zip", true)]
    [InlineData("http://github.com/bumper168/swiftdl/a.zip", false)]
    [InlineData("https://evil.example.com/a.zip", false)]
    [InlineData("https://github.com.evil.example.com/a.zip", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyGithubHttpsIsTrusted(string? url, bool expected)
    {
        Assert.Equal(expected, UpdateTrust.IsTrustedUrl(url, out _));
    }

    [Theory]
    [InlineData("SwiftDL-0.6.5-win-x64.zip", "SwiftDL-0.6.5-win-x64.zip")]
    [InlineData(@"..\..\evil.exe", "evil.exe")]
    [InlineData(@"C:\Windows\System32\x.dll", "x.dll")]
    [InlineData("a/b/c.zip", "c.zip")]
    [InlineData("", "update.bin")]
    [InlineData(null, "update.bin")]
    public void SafeFileNameStripsPaths(string? input, string expected)
    {
        Assert.Equal(expected, UpdateTrust.SafeFileName(input));
    }

    [Fact]
    public void EmptySignatureIsRejected()
    {
        var digest = new byte[32];
        Assert.False(UpdateTrust.VerifyDigest(digest, null));
        Assert.False(UpdateTrust.VerifyDigest(digest, ""));
        Assert.False(UpdateTrust.VerifyDigest(digest, "not-base64!!"));
    }

    [Fact]
    public void SignatureFromAnotherKeyIsRejected()
    {
        // 随便造一个签名：公钥不匹配必须验不过。
        var digest = new byte[32];
        var fake = Convert.ToBase64String(new byte[64]);
        Assert.False(UpdateTrust.VerifyDigest(digest, fake));
    }
}