using System.IO.Compression;
using System.Text;
using SwiftDL.Core.Safety;

namespace SwiftDL.Core.Tests;

public sealed class InstallerAdvisorTests
{
    [Theory]
    [InlineData("https://dl.pconline.com.cn/download/123456.html", null, "太平洋下载中心")]
    [InlineData("https://www.onlinedown.net/soft/1234.htm", null, "华军软件园")]
    [InlineData("https://xiazai.zol.com.cn/detail/1/1234.shtml", null, "ZOL 软件下载")]
    [InlineData("https://download.cnet.com/app/3000-1_4-123.exe", null, "Download.com")]
    public void Known_portals_are_flagged_as_warning(string url, string? fileName, string portal)
    {
        var risk = InstallerAdvisor.AnalyzeUrl(url, fileName);

        Assert.True(risk.IsInstaller);
        Assert.Equal(InstallerRiskLevel.Warning, risk.Level);
        Assert.Contains(InstallerRiskReason.ThirdPartyPortal, risk.Reasons);
        Assert.Equal(portal, risk.PortalName);
    }

    [Theory]
    [InlineData("https://download.example.com/tool.zip")]
    [InlineData("https://cdn.example.org/video.mp4")]
    public void Ordinary_links_are_not_flagged(string url)
    {
        var risk = InstallerAdvisor.AnalyzeUrl(url);

        Assert.Equal(InstallerRiskLevel.None, risk.Level);
        Assert.DoesNotContain(InstallerRiskReason.ThirdPartyPortal, risk.Reasons);
    }

    [Fact]
    public void Installer_file_on_official_host_is_treated_as_installer()
    {
        var risk = InstallerAdvisor.AnalyzeUrl("https://www.example.com/download/setup.exe");

        Assert.True(risk.IsInstaller);
        Assert.Equal(InstallerRiskLevel.None, risk.Level);
    }

    [Fact]
    public void Unsigned_installer_with_bundled_name_is_danger()
    {
        var path = CreateFakeInstaller("捆绑测试安装包.exe", "2345加速浏览器");
        try
        {
            var file = InstallerAdvisor.AnalyzeFile(path);

            Assert.True(file.IsInstaller);
            Assert.Equal(InstallerRiskLevel.Danger, file.Level);
            Assert.Contains("2345 系列", file.BundledSoftware);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Own_brand_name_is_not_reported_as_bundled()
    {
        var path = CreateFakeInstaller("迅雷安装包.exe", "迅雷");
        try
        {
            var file = InstallerAdvisor.AnalyzeFile(path);

            Assert.DoesNotContain("迅雷", file.BundledSoftware);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Portal_plus_unsigned_file_escalates_to_danger()
    {
        var url = InstallerAdvisor.AnalyzeUrl("https://www.onlinedown.net/soft/setup.exe");
        var file = new InstallerRiskReport
        {
            Level = InstallerRiskLevel.Notice,
            IsInstaller = true,
            IsSigned = false,
            Reasons = [InstallerRiskReason.UnsignedInstaller]
        };

        var merged = InstallerAdvisor.Merge(url, file);

        Assert.Equal(InstallerRiskLevel.Danger, merged.Level);
        Assert.Contains(InstallerRiskReason.UnsignedFromPortal, merged.Reasons);
        Assert.Equal("华军软件园", merged.PortalName);
    }

    [Fact]
    public void Signed_portal_installer_stays_warning()
    {
        var url = InstallerAdvisor.AnalyzeUrl("https://www.onlinedown.net/soft/setup.exe");
        var file = new InstallerRiskReport
        {
            Level = InstallerRiskLevel.None,
            IsInstaller = true,
            IsSigned = true
        };

        var merged = InstallerAdvisor.Merge(url, file);

        Assert.Equal(InstallerRiskLevel.Warning, merged.Level);
    }

    [Fact]
    public void Zip_with_two_installers_is_warning()
    {
        var path = Path.Combine(Path.GetTempPath(), $"swiftdl-zip-{Guid.NewGuid():N}.zip");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "setup-a.exe");
            WriteEntry(archive, "setup-b.exe");
            WriteEntry(archive, "readme.txt");
        }

        try
        {
            var risk = InstallerAdvisor.AnalyzeFile(path);

            Assert.True(risk.IsInstaller);
            Assert.Equal(2, risk.InstallerCount);
            Assert.Equal(InstallerRiskLevel.Warning, risk.Level);
            Assert.Contains(InstallerRiskReason.MultipleInstallers, risk.Reasons);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void WriteEntry(ZipArchive archive, string name)
    {
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        stream.Write(Encoding.UTF8.GetBytes("MZ"));
    }

    /// <summary>伪造一个带 MZ 头与指定 UTF-16 字符串的文件，用于验证扫描与自名排除。</summary>
    private static string CreateFakeInstaller(string fileName, string marker)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"swiftdl-safety-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        var bytes = new List<byte> { (byte)'M', (byte)'Z' };
        bytes.AddRange(new byte[60]);
        bytes.AddRange(Encoding.Unicode.GetBytes(marker));
        File.WriteAllBytes(path, bytes.ToArray());
        return path;
    }
}
