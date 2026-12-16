using System.ComponentModel;
using System.IO;
using System.Windows.Media;
using SwiftDL.Core.Localization;
using SwiftDL.Core.Models;
using SwiftDL.Core.Safety;
using Brush = System.Windows.Media.Brush;

namespace SwiftDL.App;

/// <summary>列表行视图模型，直接映射 DownloadTask 的实时状态。</summary>
public sealed class TaskItemViewModel : INotifyPropertyChanged
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".flv", ".wmv", ".webm", ".ts", ".m2ts", ".rmvb", ".mpg", ".mpeg", ".m4v"
    };

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".aac", ".m4a", ".ogg", ".wma", ".ape", ".opus"
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso", ".cab", ".zst"
    };

    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".csv", ".epub", ".chm"
    };

    private static readonly HashSet<string> ProgramExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".apk", ".dmg", ".pkg", ".deb", ".rpm", ".appimage", ".bat", ".ps1"
    };

    private readonly DownloadTask _task;

    public TaskItemViewModel(DownloadTask task) => _task = task;

    public string Id => _task.Id;

    public int Priority => _task.Priority;

    public string Url => _task.Url;

    public string FileName => _task.FileName;

    public string FilePath => _task.FilePath;

    public bool IsTorrent => _task.IsTorrent;

    /// <summary>列表第二行显示的目录，避免长路径挤掉文件名。</summary>
    public string DirectoryText
    {
        get
        {
            try
            {
                var directory = Path.GetDirectoryName(_task.FilePath);
                return string.IsNullOrEmpty(directory) ? _task.FilePath : directory;
            }
            catch (Exception)
            {
                return _task.FilePath;
            }
        }
    }

    public double ProgressPercent => _task.Progress * 100;

    /// <summary>未知总长度的媒体流（HLS/DASH）下载中使用不确定进度条。</summary>
    public bool IsProgressIndeterminate =>
        _task.Status == DownloadStatus.Downloading && _task.TotalBytes <= 0;

    public string SizeText => _task.TotalBytes > 0
        ? $"{FormatSize(_task.DownloadedBytes)} / {FormatSize(_task.TotalBytes)}"
        : FormatSize(_task.DownloadedBytes);

    public string ProgressText => _task.TotalBytes > 0
        ? $"{ProgressPercent:0.0}%"
        : _task.Status == DownloadStatus.Completed ? "100%" : "--";

    public string SpeedText => _task.Status == DownloadStatus.Downloading && _task.SpeedBytesPerSecond > 0
        ? $"{FormatSize((long)_task.SpeedBytesPerSecond)}/s"
        : "--";

    public double SpeedBytesPerSecond => _task.SpeedBytesPerSecond;

    public string RemainingText
    {
        get
        {
            if (_task.Status != DownloadStatus.Downloading ||
                _task.TotalBytes <= 0 ||
                _task.SpeedBytesPerSecond <= 0)
            {
                return "--";
            }

            var remaining = _task.TotalBytes - _task.DownloadedBytes;
            if (remaining <= 0)
            {
                return "00:00";
            }

            var seconds = (long)Math.Ceiling(remaining / _task.SpeedBytesPerSecond);
            return seconds >= 3600
                ? $"{seconds / 3600}:{seconds % 3600 / 60:00}:{seconds % 60:00}"
                : $"{seconds / 60:00}:{seconds % 60:00}";
        }
    }

    public string ConnectionText => _task.Status == DownloadStatus.Downloading && _task.ConnectionCount > 0
        ? _task.ConnectionCount.ToString()
        : "--";

    public string PriorityText => _task.Priority switch
    {
        <= DownloadTask.HighPriority => "高",
        >= DownloadTask.LowPriority => "低",
        _ => "普通"
    };

    public string StatusText => _task.Status switch
    {
        DownloadStatus.Queued => L10n.T("st_queued"),
        // 已经离开队列、但还在探测 URL / 等服务器响应头：显示「连接中」，
        // 别再沿用「排队中」，否则慢链接上看起来像卡在队列里。
        DownloadStatus.Downloading => IsWaitingForServer ? L10n.T("st_connecting") : L10n.T("st_downloading"),
        DownloadStatus.Paused => L10n.T("st_paused"),
        DownloadStatus.Completed => _task.IsSeeding ? L10n.T("st_seeding") : L10n.T("st_completed"),
        DownloadStatus.Failed => L10n.T("st_failed"),
        DownloadStatus.Canceled => L10n.T("st_canceled"),
        _ => "-"
    };

    /// <summary>已开始执行但还没拿到任何数据（握手 / 等首字节 / 获取种子元数据）。</summary>
    private bool IsWaitingForServer =>
        _task.DownloadedBytes <= 0 &&
        _task.SpeedBytesPerSecond <= 0 &&
        _task.ConnectionCount <= 0;

    /// <summary>侧栏「全部/下载中/已完成/未完成/失败」筛选用的分组键。</summary>
    public string StatusCategory => _task.Status switch
    {
        DownloadStatus.Downloading => "active",
        DownloadStatus.Queued => "pending",
        DownloadStatus.Paused => "pending",
        DownloadStatus.Completed => "done",
        DownloadStatus.Failed => "failed",
        DownloadStatus.Canceled => "failed",
        _ => "pending"
    };

    /// <summary>按扩展名归类的分组键，供侧栏类型筛选。</summary>
    public string TypeCategory
    {
        get
        {
            if (_task.IsTorrent || _task.Url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
            {
                return "torrent";
            }

            var extension = Path.GetExtension(_task.FilePath);
            if (VideoExtensions.Contains(extension))
            {
                return "video";
            }

            if (AudioExtensions.Contains(extension))
            {
                return "audio";
            }

            if (ArchiveExtensions.Contains(extension))
            {
                return "archive";
            }

            if (DocumentExtensions.Contains(extension))
            {
                return "doc";
            }

            if (ProgramExtensions.Contains(extension))
            {
                return "program";
            }

            return "other";
        }
    }

    /// <summary>左侧彩色图标块里显示的短标签。</summary>
    public string IconText
    {
        get
        {
            switch (TypeCategory)
            {
                case "video": return "VID";
                case "audio": return "AUD";
                case "archive": return "ZIP";
                case "doc": return "DOC";
                case "program": return "EXE";
                case "torrent": return "BT";
            }

            var extension = Path.GetExtension(_task.FilePath).TrimStart('.');
            return extension.Length == 0 ? "FILE" : extension.ToUpperInvariant()[..Math.Min(4, extension.Length)];
        }
    }

    public Brush IconBg => TypeCategory switch
    {
        "video" => Brush("#E8F0FF"),
        "audio" => Brush("#F3E9FF"),
        "archive" => Brush("#FFF1E2"),
        "doc" => Brush("#E7F6EE"),
        "program" => Brush("#FFE9EA"),
        "torrent" => Brush("#E6F6F7"),
        _ => Brush("#EEF0F5")
    };

    public Brush IconFg => TypeCategory switch
    {
        "video" => Brush("#2F5BEA"),
        "audio" => Brush("#7B4BD1"),
        "archive" => Brush("#B96A12"),
        "doc" => Brush("#0E7A46"),
        "program" => Brush("#C0323B"),
        "torrent" => Brush("#0E7A85"),
        _ => Brush("#5B647C")
    };

    public Brush StatusBg => _task.Status switch
    {
        DownloadStatus.Completed => Brush("#E7F6EE"),
        DownloadStatus.Failed => Brush("#FDECEE"),
        DownloadStatus.Canceled => Brush("#EEF0F5"),
        DownloadStatus.Downloading => Brush("#E9F1FF"),
        DownloadStatus.Paused => Brush("#FFF4E3"),
        _ => Brush("#F0F3F9")
    };

    public Brush StatusFg => _task.Status switch
    {
        DownloadStatus.Completed => Brush("#0E7A46"),
        DownloadStatus.Failed => Brush("#C0323B"),
        DownloadStatus.Canceled => Brush("#5B647C"),
        DownloadStatus.Downloading => Brush("#2358C9"),
        DownloadStatus.Paused => Brush("#A15C00"),
        _ => Brush("#5B647C")
    };

    /// <summary>安装包体检结果，供「安全」列显示徽标与提示。</summary>
    public InstallerRiskReport? Risk => _task.Risk;

    /// <summary>只有判定为安装包时才显示安全徽标，普通文件列留空。</summary>
    public bool HasSafety => _task.Risk is { IsInstaller: true };

    public string SafetyText => _task.Risk?.LevelText ?? string.Empty;

    public Brush SafetyBg => _task.Risk?.Level switch
    {
        InstallerRiskLevel.Danger => Brush("#FDECEE"),
        InstallerRiskLevel.Warning => Brush("#FFF4E3"),
        InstallerRiskLevel.Notice => Brush("#F0F3F9"),
        _ => Brush("#E7F6EE")
    };

    public Brush SafetyFg => _task.Risk?.Level switch
    {
        InstallerRiskLevel.Danger => Brush("#C0323B"),
        InstallerRiskLevel.Warning => Brush("#A15C00"),
        InstallerRiskLevel.Notice => Brush("#5B647C"),
        _ => Brush("#0E7A46")
    };

    public string SafetyTip
    {
        get
        {
            if (_task.Risk is not { IsInstaller: true } risk)
            {
                return string.Empty;
            }

            var details = risk.Details();
            if (details.Count == 0)
            {
                details = [L10n.T("risk_safe_tip")];
            }

            return $"{risk.LevelText}：{FileName}\n· " + string.Join("\n· ", details);
        }
    }

    public bool CanPause => _task.Status is DownloadStatus.Queued or DownloadStatus.Downloading;

    public bool IsDownloading => _task.Status == DownloadStatus.Downloading;

    /// <summary>磁力任务靠磁盘数据继续，HTTP 任务依赖服务器支持 Range 才能断点续传。</summary>
    public bool IsResumable =>
        _task.Url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) || _task.SupportsRange;

    public bool CanResume => _task.Status is DownloadStatus.Paused or DownloadStatus.Failed;

    public bool CanCancel => _task.Status is DownloadStatus.Queued or DownloadStatus.Downloading
        or DownloadStatus.Paused or DownloadStatus.Failed;

    /// <summary>已结束的任务（完成/失败/取消）可以重新下载。</summary>
    public bool CanRestart => _task.Status is DownloadStatus.Completed
        or DownloadStatus.Failed or DownloadStatus.Canceled;

    /// <summary>文件下载完成后可打开；磁力任务保存为目录，目录存在即可打开。</summary>
    public bool IsFileAvailable => File.Exists(_task.FilePath) || Directory.Exists(_task.FilePath);

    public string PauseLabel => L10n.T("pause");

    public string ResumeLabel => L10n.T("resume");

    public string CancelLabel => L10n.T("cancel");

    public string OpenLabel => L10n.T("open");

    public string ToolTipText => string.IsNullOrEmpty(_task.ErrorMessage)
        ? $"{_task.Url}\n{L10n.T("save_to")}: {_task.FilePath}"
        : $"{_task.Url}\n{L10n.T("save_to")}: {_task.FilePath}\n{_task.ErrorMessage}";

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static string FormatSize(long bytes)
    {
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : $"{value:0.0} {Units[unit]}";
    }
}
