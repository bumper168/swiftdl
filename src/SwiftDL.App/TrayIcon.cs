using System.Drawing;
using WinForms = System.Windows.Forms;

namespace SwiftDL.App;

/// <summary>托盘图标：关闭窗口后应用继续在后台下载。</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ContextMenuStrip _menu;

    public TrayIcon(Action showWindow, Action exit)
    {
        var openItem = new WinForms.ToolStripMenuItem(L10n.T("tray_open"));
        openItem.Click += (_, _) => showWindow();

        var exitItem = new WinForms.ToolStripMenuItem(L10n.T("tray_exit"));
        exitItem.Click += (_, _) => exit();

        _menu = new WinForms.ContextMenuStrip();
        _menu.Items.Add(openItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _icon = new WinForms.NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = L10n.T("app_title"),
            Visible = true,
            ContextMenuStrip = _menu
        };
        _icon.DoubleClick += (_, _) => showWindow();
    }

    /// <summary>托盘图标取自 exe 自带的资源图标，保证与任务栏/开始菜单一致。</summary>
    private static Icon LoadAppIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var icon = Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                {
                    return icon;
                }
            }
        }
        catch
        {
            // 取不到就用系统默认图标，不影响功能。
        }

        return SystemIcons.Application;
    }

    public void ShowBalloon(string title, string text, bool isError = false) =>
        _icon.ShowBalloonTip(
            3000,
            title,
            text,
            isError ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
