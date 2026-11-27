using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using SwiftDL.Core;
using SwiftDL.Core.Localization;
using SwiftDL.Core.Models;

namespace SwiftDL.Desktop;

/// <summary>任务列表的一行。后台线程改 DownloadTask，本类只在 UI 线程刷新绑定属性。</summary>
public sealed class TaskRow : INotifyPropertyChanged
{
    private static readonly IBrush Green = new SolidColorBrush(Color.Parse("#1F9D55"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#D64545"));
    private static readonly IBrush Blue = new SolidColorBrush(Color.Parse("#3B6CF6"));
    private static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#B7791F"));
    private static readonly IBrush Gray = new SolidColorBrush(Color.Parse("#8A94A3"));

    private string _name = string.Empty;
    private string _detail = string.Empty;
    private double _progress;
    private string _progressText = string.Empty;
    private string _speedText = string.Empty;
    private string _statusText = string.Empty;
    private string _actionText = string.Empty;
    private string _cancelText = string.Empty;
    private string _openText = string.Empty;
    private IBrush _statusBrush = Gray;
    private DownloadStatus _status = DownloadStatus.Queued;

    public TaskRow(DownloadTask task)
    {
        Id = task.Id;
        Update(task);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool _isVisible = true;

    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }

    public string Id { get; }

    public string Name { get => _name; private set => Set(ref _name, value); }

    public string Detail { get => _detail; private set => Set(ref _detail, value); }

    public double Progress { get => _progress; private set => Set(ref _progress, value); }

    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }

    public string SpeedText { get => _speedText; private set => Set(ref _speedText, value); }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    public IBrush StatusBrush { get => _statusBrush; private set => Set(ref _statusBrush, value); }

    public string ActionText { get => _actionText; private set => Set(ref _actionText, value); }

    public string CancelText { get => _cancelText; private set => Set(ref _cancelText, value); }

    public string OpenText { get => _openText; private set => Set(ref _openText, value); }

    public void Update(DownloadTask task)
    {
        Name = task.FileName.Length > 0 ? task.FileName : task.Url;
        var url = task.Url.Length > 72 ? task.Url[..69] + "…" : task.Url;
        Detail = url;
        Progress = task.Progress;
        ProgressText = task.TotalBytes > 0
            ? $"{task.Progress * 100:0.#}%   {FormatBytes(task.DownloadedBytes)} / {FormatBytes(task.TotalBytes)}"
            : $"{task.Progress * 100:0.#}%   {FormatBytes(task.DownloadedBytes)}";
        SpeedText = task.Status == DownloadStatus.Downloading ? FormatSpeed(task.SpeedBytesPerSecond) : "—";

        _status = task.Status;
        StatusText = task.Status switch
        {
            DownloadStatus.Queued => L10n.T("st_queued"),
            DownloadStatus.Downloading => L10n.T("st_downloading"),
            DownloadStatus.Paused => L10n.T("st_paused"),
            DownloadStatus.Completed => L10n.T("st_completed"),
            DownloadStatus.Failed => L10n.T("st_failed"),
            _ => L10n.T("st_canceled")
        };
        StatusBrush = task.Status switch
        {
            DownloadStatus.Completed => Green,
            DownloadStatus.Failed or DownloadStatus.Canceled => Red,
            DownloadStatus.Paused => Amber,
            DownloadStatus.Downloading => Blue,
            _ => Gray
        };
        ActionText = task.Status is DownloadStatus.Paused or DownloadStatus.Failed or DownloadStatus.Canceled
            ? L10n.T("resume")
            : L10n.T("pause");
        CancelText = L10n.T("cancel");
        OpenText = L10n.T("open");
    }

    public bool IsRunningLike => _status is DownloadStatus.Downloading or DownloadStatus.Queued;

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 0 => "—",
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB"
    };

    private static string FormatSpeed(double bytesPerSecond) => bytesPerSecond <= 0
        ? "—"
        : bytesPerSecond < 1024 * 1024
            ? $"{bytesPerSecond / 1024:0.#} KB/s"
            : $"{bytesPerSecond / (1024 * 1024):0.#} MB/s";

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
