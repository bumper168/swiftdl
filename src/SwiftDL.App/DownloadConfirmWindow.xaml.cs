using System.IO;
using System.Windows;
using SwiftDL.Core;

namespace SwiftDL.App;

/// <summary>浏览器扩展提交下载前弹出的确认窗口，可以在开始前修改保存位置。</summary>
public partial class DownloadConfirmWindow : Window
{
    private readonly bool _isTorrent;

    public DownloadConfirmWindow(string url, string? fileName, bool isTorrent, string suggestedPath)
    {
        InitializeComponent();

        _isTorrent = isTorrent;
        FileText.Text = string.IsNullOrWhiteSpace(fileName) ? L10n.T("cf_unknown_name") : fileName;
        UrlText.Text = url;
        PathBox.Text = suggestedPath;
        PathLabel.Text = isTorrent ? L10n.T("set_savedir") : L10n.T("save_to");

        QuestionText.Text = L10n.T("cf_question");
        BrowseButton.Content = L10n.T("browse");
        RememberBox.Content = L10n.T("cf_remember");
        DownloadButton.Content = L10n.T("cf_download");
        CancelButton.Content = L10n.T("cancel");
        L10n.ApplyFlow(this);

        Title = !isTorrent
            ? L10n.T("cf_title")
            : TorrentDownloadService.IsTorrentFile(url)
                ? L10n.T("cf_title_torrent")
                : L10n.T("cf_title_magnet");
    }

    /// <summary>用户确认后的保存位置：普通文件为完整路径，磁力任务为目录。</summary>
    public string? ResultPath { get; private set; }

    /// <summary>是否勾选了「以后都保存到此位置」。</summary>
    public bool RememberPath => RememberBox.IsChecked == true;

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (_isTorrent)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = L10n.T("cf_choose_dir"),
                InitialDirectory = SafeDirectory(PathBox.Text)
            };

            if (dialog.ShowDialog(this) == true)
            {
                // 磁力任务保留种子名称作为子目录，避免把文件直接铺到用户选择的目录里。
                var name = Path.GetFileName(PathBox.Text.TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                PathBox.Text = string.IsNullOrWhiteSpace(name)
                    ? dialog.FolderName
                    : Path.Combine(dialog.FolderName, name);
            }

            return;
        }

        var fileDialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = L10n.T("cf_choose_file"),
            FileName = Path.GetFileName(PathBox.Text),
            InitialDirectory = SafeDirectory(PathBox.Text),
            OverwritePrompt = true,
            Filter = $"{L10n.T("cf_all_files")}|*.*"
        };

        if (fileDialog.ShowDialog(this) == true)
        {
            PathBox.Text = fileDialog.FileName;
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var path = PathBox.Text.Trim();
        if (path.Length == 0)
        {
            System.Windows.MessageBox.Show(this, L10n.T("cf_empty_path"), L10n.T("cf_title"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            Path.GetFullPath(path);
        }
        catch (Exception)
        {
            System.Windows.MessageBox.Show(this, L10n.T("cf_bad_path"), L10n.T("cf_title"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ResultPath = path;
        DialogResult = true;
    }

    private static string SafeDirectory(string path)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            return Directory.Exists(directory) ? directory : string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}
