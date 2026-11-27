using System.Windows;
using CoreL10n = SwiftDL.Core.Localization.L10n;

namespace SwiftDL.App;

/// <summary>
/// WPF 侧的本地化适配层：词表已移到 <see cref="SwiftDL.Core.Localization.L10n"/>，
/// 这里只保留 WPF 专用的 FlowDirection 处理与原有 API，避免改动各窗口调用点。
/// </summary>
public static class L10n
{
    public const string Zh = CoreL10n.Zh;
    public const string En = CoreL10n.En;
    public const string Ru = CoreL10n.Ru;
    public const string Fr = CoreL10n.Fr;
    public const string De = CoreL10n.De;
    public const string Ar = CoreL10n.Ar;
    public const string Es = CoreL10n.Es;
    public const string Pt = CoreL10n.Pt;

    public static (string Id, string Name)[] Languages => CoreL10n.Languages;

    public static string Current => CoreL10n.Current;

    public static bool IsRtl => CoreL10n.IsRtl;

    public static string Normalize(string? id) => CoreL10n.Normalize(id);

    public static void Set(string? id) => CoreL10n.Set(id);

    public static string T(string key, params object?[] args) => CoreL10n.T(key, args);

    /// <summary>阿拉伯语时整窗从右到左排布。</summary>
    public static void ApplyFlow(Window window) =>
        window.FlowDirection = IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
}
