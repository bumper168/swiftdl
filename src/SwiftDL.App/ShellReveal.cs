using System.Diagnostics;
using System.IO;
using System.Windows;

namespace SwiftDL.App;

/// <summary>
/// 在资源管理器里定位文件。explorer.exe 收到不存在的路径时会退回「文档」或「桌面」，
/// 看起来像是打开了错误的位置，所以这里先做存在性判断，再决定选文件、开目录还是提示。
/// </summary>
internal static class ShellReveal
{
    public static void Reveal(string? filePath, Window? owner = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        var target = filePath.Trim().Trim('"');
        try
        {
            // 相对路径直接交给 explorer 会被解析到“文档”，先补成绝对路径。
            if (!System.IO.Path.IsPathRooted(target))
            {
                target = System.IO.Path.GetFullPath(target);
            }
        }
        catch (Exception)
        {
            // 路径非法就保持原样，后面的存在性判断会兜底。
        }

        try
        {
            if (Directory.Exists(target))
            {
                Start($"\"{target}\"");
                return;
            }

            if (File.Exists(target))
            {
                Start($"/select,\"{target}\"");
                return;
            }

            // 文件被移走/改名了：目录还在就打开目录，别让 explorer 跳到「文档」。
            var directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
            {
                Start($"\"{directory}\"");
                return;
            }

            System.Windows.MessageBox.Show(
                owner ?? System.Windows.Application.Current?.MainWindow,
                L10n.T("msg_path_missing", target),
                L10n.T("msg_open_failed"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                owner ?? System.Windows.Application.Current?.MainWindow,
                ex.Message,
                L10n.T("msg_open_failed"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private static void Start(string arguments) =>
        Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });
}
