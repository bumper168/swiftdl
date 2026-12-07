using SwiftDL.Core.Localization;

namespace SwiftDL.Core.Safety;

/// <summary>安装包风险等级。Warning 及以上才会弹窗提醒。</summary>
public enum InstallerRiskLevel
{
    None = 0,
    Notice = 1,
    Warning = 2,
    Danger = 3
}

/// <summary>风险来源，界面按语言翻译成说明文字。</summary>
public enum InstallerRiskReason
{
    None = 0,
    ThirdPartyPortal = 1,
    UnsignedInstaller = 2,
    BundledSoftware = 3,
    MultipleInstallers = 4,
    UnsignedFromPortal = 5
}

/// <summary>
/// 一次安装包体检的结果。URL 阶段只能判断下载站与文件名，文件落地后再补充签名、
/// 捆绑软件名称等证据，用 <see cref="InstallerAdvisor.Merge"/> 合并。
/// </summary>
public sealed class InstallerRiskReport
{
    public static InstallerRiskReport None { get; } = new();

    public InstallerRiskLevel Level { get; init; }

    public string Host { get; init; } = string.Empty;

    /// <summary>命中的下载站显示名，例如「华军软件园」。</summary>
    public string PortalName { get; init; } = string.Empty;

    public string FileName { get; init; } = string.Empty;

    /// <summary>是否为安装包类文件（exe/msi/msix/appx 或压缩包内含安装程序）。</summary>
    public bool IsInstaller { get; init; }

    /// <summary>PE 证书表是否存在；null 表示无法判断（非 PE 或读取失败）。</summary>
    public bool? IsSigned { get; init; }

    public string? CompanyName { get; init; }

    public string? ProductName { get; init; }

    /// <summary>命中的常见捆绑软件名称（已排除安装包自身品牌）。</summary>
    public IReadOnlyList<string> BundledSoftware { get; init; } = Array.Empty<string>();

    public IReadOnlyList<InstallerRiskReason> Reasons { get; init; } = Array.Empty<InstallerRiskReason>();

    /// <summary>压缩包内的安装程序数量。</summary>
    public int InstallerCount { get; init; }

    public bool ShouldWarn => Level >= InstallerRiskLevel.Warning;

    public string LevelKey => Level switch
    {
        InstallerRiskLevel.Danger => "risk_danger",
        InstallerRiskLevel.Warning => "risk_warn",
        InstallerRiskLevel.Notice => "risk_notice",
        _ => "risk_safe"
    };

    public string LevelText => L10n.T(LevelKey);

    /// <summary>把命中的证据翻译成可读条目，供弹窗与提示框展示。</summary>
    public IReadOnlyList<string> Details()
    {
        var lines = new List<string>();
        foreach (var reason in Reasons)
        {
            switch (reason)
            {
                case InstallerRiskReason.ThirdPartyPortal:
                    lines.Add(L10n.T("risk_reason_portal", PortalName.Length > 0 ? PortalName : Host));
                    break;
                case InstallerRiskReason.UnsignedInstaller:
                    lines.Add(L10n.T("risk_reason_unsigned"));
                    break;
                case InstallerRiskReason.UnsignedFromPortal:
                    lines.Add(L10n.T("risk_reason_portal_unsigned"));
                    break;
                case InstallerRiskReason.BundledSoftware:
                    lines.Add(L10n.T("risk_reason_bundled", string.Join("、", BundledSoftware)));
                    break;
                case InstallerRiskReason.MultipleInstallers:
                    lines.Add(L10n.T("risk_reason_multi", InstallerCount));
                    break;
            }
        }

        if (IsSigned == true && lines.Count == 0)
        {
            lines.Add(L10n.T("risk_reason_signed", CompanyName ?? ProductName ?? FileName));
        }

        return lines;
    }

    public override string ToString() => $"InstallerRisk[{Level}] {FileName} {string.Join("|", Reasons)}";
}
