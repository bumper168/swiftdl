using System.Windows;
using System.Windows.Media;

namespace SwiftDL.App;

/// <summary>
/// 主题配色：XAML 里所有颜色都走 DynamicResource，切换时只替换这一份字典，界面立即变色。
/// 四套配色：浅色 / 深色 / 午夜蓝 / 暖沙。
/// </summary>
internal static class ThemeManager
{
    public const string Light = "Light";
    public const string Dark = "Dark";
    public const string Midnight = "Midnight";
    public const string Sand = "Sand";

    public static readonly (string Id, string Name)[] Themes =
    [
        (Light, "浅色"),
        (Dark, "深色"),
        (Midnight, "午夜蓝"),
        (Sand, "暖沙")
    ];

    public static string DisplayName(string? id) =>
        Themes.FirstOrDefault(theme => string.Equals(theme.Id, id, StringComparison.OrdinalIgnoreCase)).Name ?? "浅色";

    public static void Apply(string? theme)
    {
        var app = System.Windows.Application.Current;
        if (app is null)
        {
            return;
        }

        var palette = Palette(theme);
        var resources = new ResourceDictionary();
        foreach (var (key, value) in palette)
        {
            resources[key] = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(value));
        }

        for (var index = app.Resources.MergedDictionaries.Count - 1; index >= 0; index--)
        {
            var dictionary = app.Resources.MergedDictionaries[index];
            if (dictionary.Contains("WindowBg"))
            {
                app.Resources.MergedDictionaries.RemoveAt(index);
            }
        }

        app.Resources.MergedDictionaries.Add(resources);
    }

    private static Dictionary<string, string> Palette(string? theme)
    {
        var id = theme?.Trim() switch
        {
            Dark => Dark,
            Midnight => Midnight,
            Sand => Sand,
            _ => Light
        };

        return id switch
        {
            Dark => new Dictionary<string, string>
            {
                ["WindowBg"] = "#101216",
                ["SidebarBg"] = "#171A20",
                ["PanelBg"] = "#171A20",
                ["PanelBorder"] = "#262B35",
                ["Divider"] = "#21262F",
                ["HeaderBg"] = "#14171C",
                ["TextPrimary"] = "#E9ECF3",
                ["TextMuted"] = "#A9B3C7",
                ["ControlBg"] = "#1D2129",
                ["ControlBorder"] = "#2C323D",
                ["ButtonBg"] = "#232833",
                ["ButtonText"] = "#E9ECF3",
                ["ButtonHoverBg"] = "#2C323F",
                ["AccentBg"] = "#5B7CFF",
                ["AccentText"] = "#FFFFFF",
                ["AccentSoftBg"] = "#1E2747",
                ["AccentSoftText"] = "#93A9FF",
                ["HintBg"] = "#1A2136",
                ["HintText"] = "#9BB0FF",
                ["RowHover"] = "#1C2029",
                ["RowSelected"] = "#232A3D",
                ["TrackBg"] = "#262C36",
                ["SuccessBg"] = "#162D22",
                ["SuccessText"] = "#58D68D",
                ["DangerBg"] = "#332025",
                ["DangerText"] = "#FF8A8A",
                ["WarnBg"] = "#332918",
                ["WarnText"] = "#FFC46B",
                ["InfoBg"] = "#16233D",
                ["InfoText"] = "#8FB4FF",
                ["ChipBg"] = "#232833",
                ["ChipText"] = "#9AA4B8"
            },
            Midnight => new Dictionary<string, string>
            {
                ["WindowBg"] = "#0A1020",
                ["SidebarBg"] = "#0E1729",
                ["PanelBg"] = "#0E1729",
                ["PanelBorder"] = "#1C2A44",
                ["Divider"] = "#16233A",
                ["HeaderBg"] = "#0C1424",
                ["TextPrimary"] = "#E6ECFA",
                ["TextMuted"] = "#A3B0CC",
                ["ControlBg"] = "#131F36",
                ["ControlBorder"] = "#22334F",
                ["ButtonBg"] = "#17253D",
                ["ButtonText"] = "#E6ECFA",
                ["ButtonHoverBg"] = "#1E2F4C",
                ["AccentBg"] = "#4C8DFF",
                ["AccentText"] = "#FFFFFF",
                ["AccentSoftBg"] = "#14284A",
                ["AccentSoftText"] = "#8FB6FF",
                ["HintBg"] = "#12203A",
                ["HintText"] = "#8FB6FF",
                ["RowHover"] = "#122038",
                ["RowSelected"] = "#17294A",
                ["TrackBg"] = "#1B2A44",
                ["SuccessBg"] = "#10281F",
                ["SuccessText"] = "#4ED08B",
                ["DangerBg"] = "#2A1620",
                ["DangerText"] = "#FF8FA0",
                ["WarnBg"] = "#2A2316",
                ["WarnText"] = "#FFC46B",
                ["InfoBg"] = "#13223F",
                ["InfoText"] = "#8FB6FF",
                ["ChipBg"] = "#17253D",
                ["ChipText"] = "#93A0B8"
            },
            Sand => new Dictionary<string, string>
            {
                ["WindowBg"] = "#F6F3EC",
                ["SidebarBg"] = "#FFFDF8",
                ["PanelBg"] = "#FFFDF8",
                ["PanelBorder"] = "#E6DFD1",
                ["Divider"] = "#EFE9DD",
                ["HeaderBg"] = "#FFFDF8",
                ["TextPrimary"] = "#2A2620",
                ["TextMuted"] = "#857C6C",
                ["ControlBg"] = "#FBF8F1",
                ["ControlBorder"] = "#E0D8C8",
                ["ButtonBg"] = "#F2EDE2",
                ["ButtonText"] = "#2A2620",
                ["ButtonHoverBg"] = "#E9E1D2",
                ["AccentBg"] = "#1F6F5C",
                ["AccentText"] = "#FFFFFF",
                ["AccentSoftBg"] = "#E4F1EC",
                ["AccentSoftText"] = "#1F6F5C",
                ["HintBg"] = "#EDF4F0",
                ["HintText"] = "#1F6F5C",
                ["RowHover"] = "#F5F1E8",
                ["RowSelected"] = "#E9F2EC",
                ["TrackBg"] = "#EDE7DA",
                ["SuccessBg"] = "#E4F1EA",
                ["SuccessText"] = "#1F6F5C",
                ["DangerBg"] = "#FAE9E6",
                ["DangerText"] = "#A83A2B",
                ["WarnBg"] = "#FAF0DA",
                ["WarnText"] = "#8A6512",
                ["InfoBg"] = "#E8EEF4",
                ["InfoText"] = "#2C5578",
                ["ChipBg"] = "#F2EDE2",
                ["ChipText"] = "#6B6352"
            },
            _ => new Dictionary<string, string>
            {
                ["WindowBg"] = "#F3F5F9",
                ["SidebarBg"] = "#FFFFFF",
                ["PanelBg"] = "#FFFFFF",
                ["PanelBorder"] = "#E4E8F0",
                ["Divider"] = "#EDF0F6",
                ["HeaderBg"] = "#FFFFFF",
                ["TextPrimary"] = "#16181D",
                ["TextMuted"] = "#78809A",
                ["ControlBg"] = "#F7F9FC",
                ["ControlBorder"] = "#DDE2EC",
                ["ButtonBg"] = "#F0F3F9",
                ["ButtonText"] = "#16181D",
                ["ButtonHoverBg"] = "#E6EBF5",
                ["AccentBg"] = "#2F5BEA",
                ["AccentText"] = "#FFFFFF",
                ["AccentSoftBg"] = "#EDF1FF",
                ["AccentSoftText"] = "#2F5BEA",
                ["HintBg"] = "#F0F4FF",
                ["HintText"] = "#2F5BEA",
                ["RowHover"] = "#F4F7FF",
                ["RowSelected"] = "#E8EEFF",
                ["TrackBg"] = "#EDF0F6",
                ["SuccessBg"] = "#E7F6EE",
                ["SuccessText"] = "#0E7A46",
                ["DangerBg"] = "#FDECEE",
                ["DangerText"] = "#C0323B",
                ["WarnBg"] = "#FFF4E3",
                ["WarnText"] = "#A15C00",
                ["InfoBg"] = "#E9F1FF",
                ["InfoText"] = "#2358C9",
                ["ChipBg"] = "#F0F3F9",
                ["ChipText"] = "#5B647C"
            }
        };
    }
}
