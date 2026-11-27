using System.Windows;
using SwiftDL.Core.Updates;

namespace SwiftDL.App;

/// <summary>新版本提示窗：立即更新 / 稍后提醒 / 跳过此版本。</summary>
public partial class UpdateWindow : Window
{
    private readonly UpdateRelease _release;
    private readonly Func<IProgress<double>, Task<string>> _download;
    private bool _busy;

    public UpdateWindow(
        UpdateRelease release,
        string currentVersion,
        Func<IProgress<double>, Task<string>> download)
    {
        InitializeComponent();

        _release = release;
        _download = download;

        try
        {
            Icon = new System.Windows.Media.Imaging.BitmapImage(
                new Uri("pack://application:,,,/Assets/swiftdl.ico"));
        }
        catch
        {
            // 图标缺失不影响弹窗。
        }

        VersionText.Text = L10n.T("upd_current", $"v{currentVersion}", $"v{release.Version}");
        if (release.PublishedAt is { } published)
        {
            VersionText.Text += "   ·   " + published.ToLocalTime().ToString("yyyy-MM-dd");
        }

        NotesText.Text = string.IsNullOrWhiteSpace(release.Notes)
            ? L10n.T("upd_latest", $"v{release.Version}")
            : release.Notes.Trim();

        ApplyLanguage();
    }

    /// <summary>用户点了「跳过此版本」。</summary>
    public bool SkipRequested { get; private set; }

    public void ApplyLanguage()
    {
        Title = L10n.T("upd_title");
        L10n.ApplyFlow(this);

        TitleText.Text = L10n.T("upd_title");
        SubText.Text = L10n.T("upd_sub");
        NotesLabel.Text = L10n.T("upd_notes");
        NowButton.Content = L10n.T("upd_now");
        LaterButton.Content = L10n.T("upd_later");
        SkipButton.Content = L10n.T("upd_skip");
    }

    private void Later_Click(object sender, RoutedEventArgs e) => Close();

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        SkipRequested = true;
        Close();
    }

    private async void Now_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        NowButton.IsEnabled = false;
        SkipButton.IsEnabled = false;
        LaterButton.IsEnabled = false;

        StatusText.Visibility = Visibility.Visible;
        StatusText.Text = L10n.T("upd_downloading", "0%");
        Progress.Visibility = Visibility.Visible;

        var progress = new Progress<double>(percent =>
        {
            Progress.Value = Math.Clamp(percent, 0, 100);
            StatusText.Text = L10n.T("upd_downloading", $"{Progress.Value:0}%");
        });

        try
        {
            var message = await _download(progress);
            Progress.Value = 100;
            StatusText.Text = string.IsNullOrWhiteSpace(message) ? L10n.T("upd_ready") : message;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            _busy = false;
            NowButton.IsEnabled = true;
            SkipButton.IsEnabled = true;
            LaterButton.IsEnabled = true;
            StatusText.Text = L10n.T("upd_failed", ex.Message);
        }
    }
}
