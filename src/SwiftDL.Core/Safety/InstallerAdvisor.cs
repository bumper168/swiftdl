using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace SwiftDL.Core.Safety;

/// <summary>
/// 安装包体检：
/// 1) 下载前按 URL 判断是否来自「爱夹带软件」的第三方下载站；
/// 2) 下载后读取 PE 文件，核对数字签名、版本信息，并扫描常见捆绑软件名称；
/// 3) 压缩包则统计其中包含几个安装程序。
/// 结果只用于提醒，不拦截下载。
/// </summary>
public static class InstallerAdvisor
{
    /// <summary>最多只扫描文件前 64 MB，足够覆盖安装包的脚本与资源段。</summary>
    private const long ScanLimit = 64L * 1024 * 1024;

    private static readonly string[] InstallerExtensions =
        [".exe", ".msi", ".msix", ".appx", ".appxbundle"];

    /// <summary>国内第三方下载站与国外聚合站：安装包普遍被重新打包并夹带推广软件。</summary>
    private static readonly (string Suffix, string Name)[] Portals =
    [
        ("onlinedown.net", "华军软件园"),
        ("huajun.com", "华军软件园"),
        ("pconline.com.cn", "太平洋下载中心"),
        ("zol.com.cn", "ZOL 软件下载"),
        ("skycn.com", "天空软件站"),
        ("xiazaiba.com", "下载吧"),
        ("crsky.com", "非凡软件站"),
        ("downxia.com", "当下软件园"),
        ("ddooo.com", "多多软件站"),
        ("9553.com", "9553 软件站"),
        ("downcc.com", "绿色资源网"),
        ("xitongzhijia.net", "系统之家"),
        ("2345.com", "2345 软件大全"),
        ("myfiles.com.cn", "软件之家"),
        ("pcdown.net", "PC 下载网"),
        ("wmzhe.com", "完美下载"),
        ("pc6.com", "PC6 下载站"),
        ("paopaoche.net", "泡泡网下载"),
        ("qqtn.com", "QQ 下载站"),
        ("softonic.com", "Softonic"),
        ("cnet.com", "Download.com"),
        ("filehippo.com", "FileHippo"),
        ("softpedia.com", "Softpedia"),
        ("uptodown.com", "Uptodown"),
        ("majorgeeks.com", "MajorGeeks"),
        ("filehorse.com", "FileHorse")
    ];

    /// <summary>常见被夹带的软件：命中任一别名即视为捆绑证据。</summary>
    private static readonly (string Name, string[] Aliases)[] BundleSignatures =
    [
        ("2345 系列", ["2345加速浏览器", "2345Explorer", "2345Pic", "2345看图王", "2345好压"]),
        ("hao123 导航", ["hao123"]),
        ("360 安全卫士", ["360安全卫士", "360Safe", "360se", "360浏览器"]),
        ("金山毒霸 / 猎豹浏览器", ["金山毒霸", "猎豹浏览器", "金山卫士", "Kingsoft Antivirus"]),
        ("驱动精灵", ["驱动精灵", "DriverGenius"]),
        ("驱动人生", ["驱动人生", "DriveTheLife"]),
        ("百度卫士 / 百度浏览器", ["百度卫士", "百度浏览器", "百度杀毒"]),
        ("腾讯电脑管家 / QQ 浏览器", ["腾讯电脑管家", "QQ浏览器", "QQBrowser"]),
        ("搜狗输入法 / 搜狗浏览器", ["搜狗输入法", "搜狗浏览器", "SogouExplorer"]),
        ("爱奇艺", ["爱奇艺", "iQIYI"]),
        ("优酷", ["优酷", "Youku"]),
        ("搜狐视频", ["搜狐视频", "SohuVideo"]),
        ("暴风影音", ["暴风影音", "Baofeng"]),
        ("迅雷", ["迅雷", "Thunder"]),
        ("快压 / 好压", ["快压", "好压"]),
        ("WPS Office", ["WPS Office", "Kingsoft Office"]),
        ("中华万年历", ["中华万年历"]),
        ("Ask 工具栏", ["Ask Toolbar", "AskBar"]),
        ("McAfee 试用版", ["McAfee"]),
        ("Norton 试用版", ["Norton"])
    ];

    public static bool LooksLikeInstaller(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var extension = Path.GetExtension(fileName);
        return InstallerExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>下载前：只依据链接与文件名判断，速度快、不联网。</summary>
    public static InstallerRiskReport AnalyzeUrl(string? url, string? fileName = null)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return InstallerRiskReport.None;
        }

        var host = uri.Host;
        var name = fileName;
        if (string.IsNullOrWhiteSpace(name))
        {
            try
            {
                name = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
            }
            catch (Exception)
            {
                name = Path.GetFileName(uri.AbsolutePath);
            }
        }

        var portal = FindPortal(host);
        var isInstaller = LooksLikeInstaller(name) || portal is not null;
        if (!isInstaller)
        {
            return new InstallerRiskReport
            {
                Host = host,
                FileName = name ?? string.Empty,
                IsInstaller = false
            };
        }

        var reasons = new List<InstallerRiskReason>();
        var level = InstallerRiskLevel.None;
        if (portal is not null)
        {
            reasons.Add(InstallerRiskReason.ThirdPartyPortal);
            level = InstallerRiskLevel.Warning;
        }

        return new InstallerRiskReport
        {
            Level = level,
            Host = host,
            PortalName = portal ?? string.Empty,
            FileName = name ?? string.Empty,
            IsInstaller = true,
            Reasons = reasons
        };
    }

    /// <summary>下载后：检查落盘文件的签名、版本信息、捆绑软件名称。</summary>
    public static InstallerRiskReport AnalyzeFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return InstallerRiskReport.None;
        }

        try
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ".zip")
            {
                return AnalyzeArchive(path);
            }

            if (!InstallerExtensions.Contains(extension))
            {
                return InstallerRiskReport.None;
            }

            var name = Path.GetFileName(path);
            var signed = HasAuthenticodeSignature(path);
            var (company, product) = ReadVersionInfo(path);
            var selfText = string.Join(" ", new[] { name, company, product }.Where(s => !string.IsNullOrEmpty(s)));
            var bundled = ScanBundledSoftware(path, selfText);

            var reasons = new List<InstallerRiskReason>();
            var level = InstallerRiskLevel.None;

            if (bundled.Count > 0)
            {
                reasons.Add(InstallerRiskReason.BundledSoftware);
                level = InstallerRiskLevel.Danger;
            }

            if (signed == false)
            {
                reasons.Add(InstallerRiskReason.UnsignedInstaller);
                level = Max(level, InstallerRiskLevel.Notice);
            }

            return new InstallerRiskReport
            {
                Level = level,
                FileName = name,
                IsInstaller = true,
                IsSigned = signed,
                CompanyName = company,
                ProductName = product,
                BundledSoftware = bundled,
                Reasons = reasons,
                InstallerCount = 1
            };
        }
        catch (Exception)
        {
            // 体检失败不能影响下载结果展示。
            return InstallerRiskReport.None;
        }
    }

    /// <summary>合并「下载前」与「下载后」两次结论：证据取并集，等级取最高。</summary>
    public static InstallerRiskReport Merge(InstallerRiskReport? urlReport, InstallerRiskReport? fileReport)
    {
        var first = urlReport ?? InstallerRiskReport.None;
        var second = fileReport ?? InstallerRiskReport.None;

        if (first.Level == InstallerRiskLevel.None && !first.IsInstaller &&
            second.Level == InstallerRiskLevel.None && !second.IsInstaller)
        {
            return first;
        }

        var reasons = first.Reasons.Concat(second.Reasons).Distinct().ToList();
        var bundled = first.BundledSoftware.Concat(second.BundledSoftware).Distinct().ToList();
        var level = Max(first.Level, second.Level);
        var isSigned = second.IsSigned ?? first.IsSigned;

        // 下载站 + 未签名：几乎可以确定是被重新打包过的安装包。
        if (reasons.Contains(InstallerRiskReason.ThirdPartyPortal) && isSigned == false)
        {
            if (!reasons.Contains(InstallerRiskReason.UnsignedFromPortal))
            {
                reasons.Add(InstallerRiskReason.UnsignedFromPortal);
            }

            level = InstallerRiskLevel.Danger;
        }

        if (bundled.Count > 0)
        {
            level = InstallerRiskLevel.Danger;
        }

        if (second.InstallerCount >= 2 || first.InstallerCount >= 2)
        {
            level = Max(level, InstallerRiskLevel.Warning);
        }

        return new InstallerRiskReport
        {
            Level = level,
            Host = second.Host.Length > 0 ? second.Host : first.Host,
            PortalName = second.PortalName.Length > 0 ? second.PortalName : first.PortalName,
            FileName = second.FileName.Length > 0 ? second.FileName : first.FileName,
            IsInstaller = first.IsInstaller || second.IsInstaller,
            IsSigned = isSigned,
            CompanyName = second.CompanyName ?? first.CompanyName,
            ProductName = second.ProductName ?? first.ProductName,
            BundledSoftware = bundled,
            Reasons = reasons,
            InstallerCount = Math.Max(first.InstallerCount, second.InstallerCount)
        };
    }

    private static InstallerRiskReport AnalyzeArchive(string path)
    {
        var name = Path.GetFileName(path);
        using var archive = ZipFile.OpenRead(path);

        var installers = archive.Entries
            .Where(entry => entry.Length > 0 &&
                            (entry.FullName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                             entry.FullName.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var reasons = new List<InstallerRiskReason>();
        var level = InstallerRiskLevel.None;
        if (installers.Count >= 2)
        {
            reasons.Add(InstallerRiskReason.MultipleInstallers);
            level = InstallerRiskLevel.Warning;
        }

        return new InstallerRiskReport
        {
            Level = level,
            FileName = name,
            IsInstaller = installers.Count > 0,
            Reasons = reasons,
            InstallerCount = installers.Count
        };
    }

    private static string? FindPortal(string host)
    {
        foreach (var (suffix, display) in Portals)
        {
            if (host.Equals(suffix, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase))
            {
                return display;
            }
        }

        return null;
    }

    /// <summary>读取 PE 可选头里的证书表：大小非 0 说明带 Authenticode 签名。</summary>
    private static bool? HasAuthenticodeSignature(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            if (stream.Length < 0x40)
            {
                return null;
            }

            stream.Position = 0x3C;
            var peOffset = reader.ReadInt32();
            if (peOffset <= 0 || peOffset + 24L >= stream.Length)
            {
                return null;
            }

            stream.Position = peOffset;
            if (reader.ReadUInt32() != 0x00004550)
            {
                return null;
            }

            var coff = reader.ReadBytes(20);
            if (coff.Length < 20)
            {
                return null;
            }

            var optionalSize = BitConverter.ToUInt16(coff, 16);
            var optionalStart = peOffset + 24L;
            if (optionalSize < 96 || optionalStart + optionalSize > stream.Length)
            {
                return null;
            }

            stream.Position = optionalStart;
            var magic = reader.ReadUInt16();
            var is64 = magic == 0x20B;
            if (magic != 0x10B && !is64)
            {
                return null;
            }

            stream.Position = optionalStart + (is64 ? 108 : 92);
            var directoryCount = reader.ReadUInt32();
            if (directoryCount <= 4)
            {
                return false;
            }

            var directoryStart = optionalStart + (is64 ? 112 : 96);
            stream.Position = directoryStart + 4 * 8;
            reader.ReadUInt32();
            var certificateSize = reader.ReadUInt32();
            return certificateSize > 0;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static (string? Company, string? Product) ReadVersionInfo(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return (Trim(info.CompanyName), Trim(info.ProductName));
        }
        catch (Exception)
        {
            return (null, null);
        }

        static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>在文件头部扫描常见捆绑软件的名称（UTF-16LE 与 UTF-8 各扫一遍）。</summary>
    private static List<string> ScanBundledSoftware(string path, string selfText)
    {
        var found = new List<string>();
        byte[] sample;
        try
        {
            using var stream = File.OpenRead(path);
            var length = (int)Math.Min(stream.Length, ScanLimit);
            sample = new byte[length];
            var read = 0;
            while (read < length)
            {
                var chunk = stream.Read(sample, read, length - read);
                if (chunk <= 0)
                {
                    break;
                }

                read += chunk;
            }

            if (read < length)
            {
                sample = sample[..read];
            }
        }
        catch (Exception)
        {
            return found;
        }

        var span = sample.AsSpan();
        foreach (var (name, aliases) in BundleSignatures)
        {
            // 安装包本身就是该软件时不算捆绑（例如迅雷安装包内含「迅雷」）。
            if (selfText.Contains(name, StringComparison.OrdinalIgnoreCase) ||
                aliases.Any(alias => selfText.Contains(alias, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            foreach (var alias in aliases)
            {
                if (span.IndexOf(Encoding.Unicode.GetBytes(alias)) >= 0 ||
                    span.IndexOf(Encoding.UTF8.GetBytes(alias)) >= 0)
                {
                    found.Add(name);
                    break;
                }
            }
        }

        return found;
    }

    private static InstallerRiskLevel Max(InstallerRiskLevel a, InstallerRiskLevel b) =>
        a >= b ? a : b;
}
