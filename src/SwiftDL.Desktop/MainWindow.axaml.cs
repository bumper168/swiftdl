using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SwiftDL.Core;
using SwiftDL.Core.Localization;
using SwiftDL.Core.Models;

namespace SwiftDL.Desktop;

public partial class MainWindow : Window
{
    private readonly DownloadManager _manager;
    private readonly ObservableCollection<TaskRow> _rows = [];
    private readonly Dictionary<string, TaskRow> _map = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _timer;
    private string _category = "all";
    private string _filter = string.Empty;

    public MainWindow(DownloadManager manager)
    {
        _manager = manager;
        InitializeComponent();

        TaskList.ItemsSource = _rows;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();

        ApplyLanguage();
        Refresh();
    }

    private void ApplyLanguage()
    {
        Title = L10n.T("app_title");
        TitleText.Text = "SwiftDL";
        SubtitleText.Text = L10n.T("app_subtitle");
        SettingsButton.Content = L10n.T("settings");
        SearchBox.Watermark = L10n.T("dl_search");
        UrlBox.Watermark = L10n.T("dl_url");
        AddButton.Content = L10n.T("dl_add");
        BatchButton.Content = L10n.T("batch");
        SpeedCaption.Text = L10n.T("total_speed");
        CategoryCaption.Text = L10n.T("cat_title");
        CatAll.Content = L10n.T("cat_all");
        CatActive.Content = L10n.T("cat_active");
        CatQueued.Content = L10n.T("cat_queued");
        CatDone.Content = L10n.T("cat_done");
        CatProblem.Content = L10n.T("cat_problem");
        OpenFolderButton.Content = L10n.T("dl_open");
        ColName.Text = L10n.T("col_file");
        ColProgress.Text = L10n.T("col_progress");
        ColSpeed.Text = L10n.T("col_speed");
        ColStatus.Text = L10n.T("col_status");
        ColAction.Text = L10n.T("col_action");
        EmptyTitle.Text = L10n.T("empty_title");
        EmptyHint.Text = L10n.T("empty_hint");
        VersionText.Text = $"{App.CurrentVersion} · {(OperatingSystem.IsLinux() ? "Linux" : OperatingSystem.IsMacOS() ? "macOS" : "Windows")}";
        SaveDirText.Text = $"{L10n.T("save")}: {_manager.Settings.SaveDirectory}";
        FlowDirection = L10n.IsRtl ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight;
    }

    private void Refresh()
    {
        var tasks = _manager.Tasks;
        var alive = new HashSet<string>(StringComparer.Ordinal);

        foreach (var task in tasks)
        {
            alive.Add(task.Id);
            var row = _map.GetValueOrDefault(task.Id);
            if (row is null)
            {
                row = new TaskRow(task);
                _map[task.Id] = row;
                _rows.Insert(0, row);
            }
            else
            {
                row.Update(task);
            }

            row.IsVisible = Matches(task);
        }

        foreach (var stale in _map.Keys.Where(id => !alive.Contains(id)).ToList())
        {
            _rows.Remove(_map[stale]);
            _map.Remove(stale);
        }

        for (var index = 0; index < tasks.Count; index++)
        {
            var row = _map[tasks[index].Id];
            var current = _rows.IndexOf(row);
            if (current != index && current >= 0)
            {
                _rows.Move(current, index);
            }
        }

        var visible = _rows.Count(row => row.IsVisible);
        EmptyState.IsVisible = visible == 0;
        TaskList.IsVisible = visible > 0;

        var total = tasks.Sum(task => task.Status == DownloadStatus.Downloading ? task.SpeedBytesPerSecond : 0);
        SpeedText.Text = total <= 0
            ? "0 B/s"
            : total < 1024 * 1024
                ? $"{total / 1024:0.#} KB/s"
                : $"{total / (1024.0 * 1024):0.##} MB/s";
    }

    private bool Matches(DownloadTask task)
    {
        var byCategory = _category switch
        {
            "active" => task.Status is DownloadStatus.Downloading or DownloadStatus.Queued,
            "queued" => task.Status is DownloadStatus.Queued or DownloadStatus.Paused,
            "done" => task.Status is DownloadStatus.Completed,
            "problem" => task.Status is DownloadStatus.Failed or DownloadStatus.Canceled,
            _ => true
        };

        if (!byCategory)
        {
            return false;
        }

        if (_filter.Length == 0)
        {
            return true;
        }

        return task.FileName.Contains(_filter, StringComparison.OrdinalIgnoreCase)
               || task.Url.Contains(_filter, StringComparison.OrdinalIgnoreCase);
    }

    private void Category_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag)
        {
            return;
        }

        _category = tag;
        foreach (var nav in new[] { CatAll, CatActive, CatQueued, CatDone, CatProblem })
        {
            nav.Classes.Remove("active");
        }

        button.Classes.Add("active");
        Refresh();
    }

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        _filter = (SearchBox.Text ?? string.Empty).Trim();
        Refresh();
    }

    private void Add_Click(object? sender, RoutedEventArgs e) => AddUrl(UrlBox.Text);

    private void UrlBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddUrl(UrlBox.Text);
            e.Handled = true;
        }
    }

    private void AddUrl(string? text)
    {
        var url = (text ?? string.Empty).Trim();
        if (url.Length == 0)
        {
            return;
        }

        try
        {
            _manager.Enqueue(url);
            UrlBox.Text = string.Empty;
            HintText.Text = L10n.T("added");
            Refresh();
        }
        catch (Exception ex)
        {
            HintText.Text = $"{L10n.T("invalid_url")} — {ex.Message}";
        }
    }

    private void Batch_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new BatchWindow();
        dialog.ShowDialog<string[]?>(this).ContinueWith(result =>
        {
            if (result.Result is { Length: > 0 } urls)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    var added = 0;
                    foreach (var url in urls)
                    {
                        try
                        {
                            _manager.Enqueue(url);
                            added++;
                        }
                        catch (Exception)
                        {
                            // 批量里单条失败不影响其它链接。
                        }
                    }

                    HintText.Text = $"{L10n.T("added")} {added}";
                    Refresh();
                });
            }
        });
    }

    private void Action_Click(object? sender, RoutedEventArgs e)
    {
        var id = GetId(sender);
        if (id is null)
        {
            return;
        }

        var row = _map.GetValueOrDefault(id);
        if (row is { IsRunningLike: true })
        {
            _manager.Pause(id);
        }
        else
        {
            _manager.Resume(id);
        }

        Refresh();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        var id = GetId(sender);
        if (id is not null)
        {
            _manager.Cancel(id);
            Refresh();
        }
    }

    private void Open_Click(object? sender, RoutedEventArgs e)
    {
        var id = GetId(sender);
        var task = id is null ? null : _manager.Tasks.FirstOrDefault(t => t.Id == id);
        if (task is null)
        {
            return;
        }

        var target = task.Status == DownloadStatus.Completed && File.Exists(task.FilePath)
            ? task.FilePath
            : Path.GetDirectoryName(task.FilePath) ?? _manager.Settings.SaveDirectory;
        RevealInShell(target);
    }

    private void OpenSaveFolder_Click(object? sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_manager.Settings.SaveDirectory);
        RevealInShell(_manager.Settings.SaveDirectory);
    }

    private void Settings_Click(object? sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(_manager);
        window.ShowDialog(this).ContinueWith(_ => Dispatcher.UIThread.Post(() =>
        {
            ApplyLanguage();
            Refresh();
        }));
    }

    private static string? GetId(object? sender) => (sender as Button)?.Tag as string;

    internal static void RevealInShell(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open", $"\"{path}\"") { UseShellExecute = false });
            }
            else
            {
                Process.Start(new ProcessStartInfo("xdg-open", $"\"{path}\"") { UseShellExecute = false });
            }
        }
        catch (Exception)
        {
            // 没有桌面环境（纯 SSH）时忽略。
        }
    }
}
