using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using SwiftDL.Core.Video;

namespace SwiftDL.App;

/// <summary>网页视频解析：粘贴页面链接 → 选择清晰度 → 由 yt-dlp 下载。</summary>
public partial class VideoGrabWindow : Window
{
    private readonly YtDlpService _service;
    private readonly string _saveDirectory;
    private CancellationTokenSource? _cts;
    private VideoInfo? _info;

    public VideoGrabWindow(string saveDirectory, string? proxyUrl = null)
    {
        InitializeComponent();

        _saveDirectory = saveDirectory;
        _service = new YtDlpService(
            SwiftDL.Core.Net.HttpClientFactory.Create(proxyUrl, TimeSpan.FromMinutes(30)),
            proxyUrl);

        try
        {
            Icon = new System.Windows.Media.Imaging.BitmapImage(
                new Uri("pack://application:,,,/Assets/swiftdl.ico"));
        }
        catch
        {
            // 图标缺失不影响使用。
        }

        UrlBox.Text = TryGetClipboardUrl();
        ApplyLanguage();
        Loaded += (_, _) => UrlBox.Focus();
    }

    private static string TryGetClipboardUrl()
    {
        try
        {
            var text = Clipboard.GetText().Trim();
            return text.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? text : string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    public void ApplyLanguage()
    {
        Title = L10n.T("vid_title");
        L10n.ApplyFlow(this);
        HeaderText.Text = L10n.T("vid_title");
        HintText.Text = L10n.T("vid_hint");
        AnalyzeButton.Content = L10n.T("vid_analyze");
        DownloadButton.Content = L10n.T("vid_download");
        CancelButton.Content = L10n.T("cancel");
        OpenFolderButton.Content = L10n.T("open_folder");
        MergeHint.Text = L10n.T("vid_container_hint");
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            MessageBox.Show(this, L10n.T("vid_bad_url"), L10n.T("vid_title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        AnalyzeButton.IsEnabled = false;
        DownloadButton.IsEnabled = false;
        FormatList.ItemsSource = null;
        StatusText.Text = L10n.T("vid_tool_install");
        Progress.Visibility = Visibility.Visible;
        Progress.Value = 0;

        var progress = new Progress<double>(value => Progress.Value = Math.Clamp(value, 0, 100));

        try
        {
            await _service.EnsureYtDlpAsync(progress);
            StatusText.Text = L10n.T("vid_analyzing");
            Progress.Value = 0;

            _info = await _service.AnalyzeAsync(url);
            FormatList.ItemsSource = _info.Formats;
            if (_info.Formats.Count > 0)
            {
                FormatList.SelectedIndex = 0;
            }

            var duration = _info.Duration is { } value && value.TotalSeconds > 0
                ? $" · {value:mm\\:ss}"
                : string.Empty;
            TitleText.Text = _info.Title + duration;
            StatusText.Text = _info.Formats.Count == 0
                ? L10n.T("vid_no_format")
                : L10n.T("vid_pick");
        }
        catch (Exception ex)
        {
            TitleText.Text = string.Empty;
            StatusText.Text = L10n.T("vid_tool_failed", ex.Message);
        }
        finally
        {
            Progress.Visibility = Visibility.Collapsed;
            AnalyzeButton.IsEnabled = true;
            DownloadButton.IsEnabled = _info?.Formats.Count > 0;
        }
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (_info is null || FormatList.SelectedItem is not VideoFormat format)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        DownloadButton.IsEnabled = false;
        AnalyzeButton.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Progress.Value = 0;

        if (format.NeedsMerge && !_service.HasFfmpeg)
        {
            var answer = MessageBox.Show(
                this,
                L10n.T("vid_ffmpeg_ask"),
                L10n.T("vid_title"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                DownloadButton.IsEnabled = true;
                AnalyzeButton.IsEnabled = true;
                Progress.Visibility = Visibility.Collapsed;
                return;
            }
        }

        var toolProgress = new Progress<double>(value =>
        {
            Progress.Value = Math.Clamp(value, 0, 100);
            StatusText.Text = L10n.T("vid_downloading_tool", $"{value:0}%");
        });

        var progress = new Progress<VideoProgress>(item =>
        {
            Progress.Value = Math.Clamp(item.Percent, 0, 100);
            var parts = new List<string> { $"{item.Percent:0.0}%" };
            if (item.Speed is { Length: > 0 })
            {
                parts.Add(item.Speed);
            }

            if (item.Eta is { Length: > 0 })
            {
                parts.Add(item.Eta);
            }

            StatusText.Text = string.Join("  ·  ", parts);
        });

        try
        {
            await _service.DownloadAsync(_info, format, _saveDirectory, progress, toolProgress, _cts.Token);
            Progress.Value = 100;
            StatusText.Text = L10n.T("vid_added", _info.Title);
            MessageBox.Show(
                this,
                L10n.T("vid_added", _info.Title),
                L10n.T("vid_title"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Close();
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L10n.T("cancel");
        }
        catch (Exception ex)
        {
            StatusText.Text = L10n.T("vid_tool_failed", ex.Message);
            MessageBox.Show(this, ex.Message, L10n.T("vid_title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            DownloadButton.IsEnabled = true;
            AnalyzeButton.IsEnabled = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_cts is { IsCancellationRequested: false })
        {
            _cts.Cancel();
            StatusText.Text = L10n.T("cancel");
            return;
        }

        Close();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(_saveDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_saveDirectory}\"") { UseShellExecute = true });
        }
        catch (Exception)
        {
            // 目录打不开时忽略。
        }
    }
}
