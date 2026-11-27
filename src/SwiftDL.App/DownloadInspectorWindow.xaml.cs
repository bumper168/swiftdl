using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SwiftDL.Core;
using SwiftDL.Core.Models;
using Brush = System.Windows.Media.Brush;

namespace SwiftDL.App;

/// <summary>连接明细里的一行分段信息。</summary>
public sealed class SegmentRow
{
    public string IndexText { get; init; } = string.Empty;

    public string RangeText { get; init; } = string.Empty;

    public string DoneText { get; init; } = string.Empty;

    public string PercentText { get; init; } = string.Empty;

    public string StateText { get; init; } = string.Empty;

    public Brush StateBrush { get; init; } = Brushes.Gray;
}

public partial class DownloadInspectorWindow : Window
{
    private static readonly Brush DoneBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2F, 0xBF, 0x71)));
    private static readonly Brush IdleBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xC9, 0xCE, 0xDC)));
    private static readonly Brush MutedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x8A, 0x90, 0xA0)));
    private static readonly Brush DoneTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2F, 0xBF, 0x71)));

    private readonly DownloadManager _manager;
    private readonly string _taskId;
    private readonly DispatcherTimer _timer;

    public DownloadInspectorWindow(DownloadManager manager, string taskId, string fileName)
    {
        InitializeComponent();

        _manager = manager;
        _taskId = taskId;
        FileNameText.Text = fileName;
        ApplyLanguage();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            Refresh();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    private void ApplyLanguage()
    {
        Title = L10n.T("ins_title");
        L10n.ApplyFlow(this);
        MapLabel.Text = L10n.T("ins_map");
        DoneLabel.Text = L10n.T("ins_done");
        ActiveLabel.Text = L10n.T("ins_active");
        IdleLabel.Text = L10n.T("ins_idle");
        ActiveConnLabel.Text = L10n.T("ins_active_conn");
        SpeedLabel.Text = L10n.T("ins_speed");
        ProgressLabel.Text = L10n.T("ins_progress");
        CloseButton.Content = L10n.T("close");
    }

    private void Refresh()
    {
        var task = _manager.Tasks.FirstOrDefault(candidate => candidate.Id == _taskId);
        var snapshot = SegmentMonitor.TrySnapshot(_taskId);

        if (task is not null)
        {
            FileNameText.Text = task.FileName;
            DetailText.Text = $"{FormatSize(task.TotalBytes)} · {L10n.T("save_to")} {task.FilePath}";
            ProgressText.Text = $"{task.Progress * 100:0.0}%";
            SpeedText.Text = task.SpeedBytesPerSecond > 0
                ? $"{FormatSize((long)task.SpeedBytesPerSecond)}/s"
                : "--";
        }

        if (snapshot is null || snapshot.Count == 0)
        {
            HintText.Visibility = Visibility.Visible;
            HintText.Text = task is null ? L10n.T("ins_hint_missing") : L10n.T("ins_hint_idle");
            SegmentList.ItemsSource = null;
            MapCanvas.Children.Clear();
            ActiveText.Text = "--";
            TipText.Text = string.Empty;
            return;
        }

        HintText.Visibility = Visibility.Collapsed;

        var active = snapshot.Count(segment => segment.Active);
        ActiveText.Text = $"{active} / {snapshot.Count}";
        TipText.Text = L10n.T("ins_tip");

        var total = snapshot.Max(segment => segment.End) + 1;
        SegmentList.ItemsSource = snapshot.Select(segment => new SegmentRow
        {
            IndexText = $"#{segment.Index + 1}",
            RangeText = $"{FormatSize(segment.Start)} → {FormatSize(segment.End)}",
            DoneText = FormatSize(segment.Done),
            PercentText = $"{segment.Progress * 100:0.0}%",
            StateText = segment.Active
                ? L10n.T("ins_active")
                : segment.Progress >= 1 ? L10n.T("ins_done") : L10n.T("ins_idle"),
            StateBrush = segment.Active
                ? AccentBrush()
                : segment.Progress >= 1 ? DoneTextBrush : MutedBrush
        }).ToList();

        DrawMap(snapshot, total);
    }

    /// <summary>按字节区间比例把每个分段画成一块彩色矩形。</summary>
    private void DrawMap(IReadOnlyList<SegmentSnapshot> snapshot, long total)
    {
        MapCanvas.Children.Clear();

        var width = MapCanvas.ActualWidth;
        if (width <= 0 || total <= 0)
        {
            return;
        }

        var accent = AccentBrush();
        foreach (var segment in snapshot)
        {
            var left = Math.Clamp(segment.Start / (double)total * width, 0, width);
            var right = Math.Clamp((segment.End + 1) / (double)total * width, 0, width);
            var segmentWidth = Math.Max(right - left, 1.5);

            var block = new Rectangle
            {
                Width = segmentWidth,
                Height = MapCanvas.Height > 0 ? MapCanvas.Height : 30,
                RadiusX = 3,
                RadiusY = 3,
                Fill = segment.Active ? accent : segment.Progress >= 1 ? DoneBrush : IdleBrush
            };

            Canvas.SetLeft(block, left);
            Canvas.SetTop(block, 0);
            MapCanvas.Children.Add(block);
        }
    }

    private static Brush AccentBrush()
    {
        var brush = Application.Current.TryFindResource("AccentBg");
        return brush is Brush found ? found : Brushes.SteelBlue;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        var units = new[] { "B", "KB", "MB", "GB", "TB" };
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{value:0} {units[unit]}" : $"{value:0.0} {units[unit]}";
    }

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
