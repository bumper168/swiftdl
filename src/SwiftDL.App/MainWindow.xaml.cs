using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SwiftDL.Core;
using SwiftDL.Core.Models;
using SwiftDL.Core.Safety;

namespace SwiftDL.App;

/// <summary>侧栏分类项：Key 用于筛选，Count 随任务状态刷新。</summary>
public sealed class CategoryItem : INotifyPropertyChanged
{
    private int _count;
    private string _name;

    public CategoryItem(string key, string name, bool isHeader = false)
    {
        Key = key;
        _name = name;
        IsHeader = isHeader;
    }

    public string Key { get; }

    public bool IsHeader { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (_name == value)
            {
                return;
            }

            _name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }

    public int Count
    {
        get => _count;
        set
        {
            if (_count == value)
            {
                return;
            }

            _count = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    private readonly DownloadManager _manager;
    private readonly ObservableCollection<TaskItemViewModel> _items = new();
    private readonly ObservableCollection<TaskItemViewModel> _visible = new();
    private readonly ObservableCollection<CategoryItem> _categories = new();
    private readonly Dictionary<string, TaskItemViewModel> _itemsById = new();

    /// <summary>待刷新的任务 Id：进度事件一秒能来几十次，合并到一次定时刷新里。</summary>
    private readonly HashSet<string> _dirtyTasks = new(StringComparer.Ordinal);
    private DispatcherTimer? _uiPump;
    private string? _lastClipboardLink;
    private string _category = "all";
    private string _search = string.Empty;
    private bool _syncingCategorySelection;

    /// <summary>顶部显示的版本号，取程序集信息版本（发布时由 -p:Version 注入）。</summary>
    private static string AppVersion()
    {
        var assembly = typeof(MainWindow).Assembly;
        var info = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(assembly)?
            .InformationalVersion;
        if (string.IsNullOrWhiteSpace(info))
        {
            info = assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        }

        var plus = info.IndexOf('+');
        return plus > 0 ? info[..plus] : info;
    }

    public MainWindow(DownloadManager manager, EndpointInfo endpoint)
    {
        InitializeComponent();

        // 窗口图标取程序自带资源，避免开发态直接跑 exe 时显示默认白框图标。
        try
        {
            Icon = new System.Windows.Media.Imaging.BitmapImage(
                new Uri("pack://application:,,,/Assets/swiftdl.ico"));
        }
        catch
        {
            // 资源缺失不影响启动。
        }

        _manager = manager;
        VersionText.Text = $"v{AppVersion()}";
        TaskList.ItemsSource = _visible;
        SavePathText.Text = manager.DefaultSaveDirectory;
        TokenText.Text = endpoint.Token;
        CategoryList.ItemsSource = _categories;

        _manager.TaskAdded += OnTaskAdded;
        _manager.TaskChanged += OnTaskChanged;
        _manager.TaskRemoved += OnTaskRemoved;
        _manager.InstallerRiskDetected += OnInstallerRiskDetected;

        // 启动或从托盘重新唤出窗口时，把剪贴板里的下载链接自动填入输入框。
        Loaded += (_, _) => FillFromClipboard();
        Activated += (_, _) => FillFromClipboard();

        // 启动恢复的历史任务直接填充列表，避免依赖事件时序。
        foreach (var task in _manager.Tasks)
        {
            var item = new TaskItemViewModel(task);
            _itemsById[task.Id] = item;
            _items.Add(item);
        }

        SyncVisible();
        UpdateStats();
        ApplyLanguage();
    }

    /// <summary>开发自检用：在列表最前面放一条指定状态的演示任务（仅 --render-main 时调用）。</summary>
    internal void AddDemoTaskForRender(DownloadStatus status, long downloaded, long total, int connections)
    {
        var task = new DownloadTask
        {
            Url = "https://example.com/SwiftDL-demo-setup.zip",
            FilePath = Path.Combine(_manager.DefaultSaveDirectory, "SwiftDL-demo-setup.zip"),
            Status = status,
            TotalBytes = total,
            DownloadedBytes = downloaded,
            ConnectionCount = connections
        };

        var item = new TaskItemViewModel(task);
        _itemsById[task.Id] = item;
        _items.Insert(0, item);
        _visible.Insert(0, item);
        UpdateStats();
    }

    /// <summary>按当前界面语言重设全部文本；切换语言后由 App 调用。</summary>
    public void ApplyLanguage()
    {        Title = L10n.T("app_title");
        L10n.ApplyFlow(this);

        SettingsButton.Content = L10n.T("settings");
        AppSubtitle.Text = L10n.T("app_subtitle");
        SearchHint.Text = L10n.T("search_placeholder");
        TotalSpeedLabel.Text = L10n.T("total_speed");
        CategoryLabel.Text = L10n.T("category");
        PairCodeLabel.Text = L10n.T("pair_code");
        CopyCodeButton.Content = L10n.T("copy_code");
        UrlHint.Text = L10n.T("url_placeholder");
        AddButton.Content = L10n.T("start_download");
        BatchButton.Content = L10n.T("batch_links");
        VideoButton.Content = L10n.T("vid_entry");
        OpenFolderButton.Content = L10n.T("open_folder");

        ColFile.Header = L10n.T("col_file");
        ColProgress.Header = L10n.T("col_progress");
        ColSpeed.Header = L10n.T("col_speed");
        ColRemaining.Header = L10n.T("col_remaining");
        ColConnections.Header = L10n.T("col_connections");
        ColPriority.Header = L10n.T("col_priority");
        ColStatus.Header = L10n.T("col_status");
        ColSafety.Header = L10n.T("risk_col_safety");
        ColActions.Header = L10n.T("col_actions");

        EmptyTitle.Text = L10n.T("empty_title");
        EmptySub.Text = L10n.T("empty_sub");
        SaveToLabel.Text = L10n.T("save_to");
        PortLabel.Text = L10n.T("status_port");

        InspectMenu.Header = L10n.T("menu_inspect");
        ConnMenu.Header = L10n.T("menu_connections");
        ConnFollowMenu.Header = L10n.T("menu_follow");
        Conn2Menu.Header = L10n.T("menu_conns", 2);
        Conn4Menu.Header = L10n.T("menu_conns", 4);
        Conn8Menu.Header = L10n.T("menu_conns", 8);
        Conn16Menu.Header = L10n.T("menu_conns", 16);
        Conn32Menu.Header = L10n.T("menu_conns", 32);
        Conn64Menu.Header = L10n.T("menu_conns", 64);
        OpenFileMenu.Header = L10n.T("menu_open_file");
        OpenFolderMenu.Header = L10n.T("menu_open_folder");
        CopyUrlMenu.Header = L10n.T("menu_copy_url");
        CopyPathMenu.Header = L10n.T("copy_path");
        PauseMenu.Header = L10n.T("pause");
        ResumeMenu.Header = L10n.T("resume");
        RestartMenu.Header = L10n.T("menu_restart");
        PriorityHighMenu.Header = L10n.T("menu_priority_high");
        PriorityNormalMenu.Header = L10n.T("menu_priority_normal");
        RemoveMenu.Header = L10n.T("menu_remove");
        RemoveWithFileMenu.Header = L10n.T("menu_remove_file");

        ReloadCategories(_category);

        foreach (var item in _items)
        {
            item.Refresh();
        }

        UpdateStats();
    }

    /// <summary>重建侧栏分类（语言切换后分类名要跟着变），并保持原来的选中项。</summary>
    private void ReloadCategories(string selectKey)
    {
        _syncingCategorySelection = true;
        _categories.Clear();
        AddCategory("all", "cat_all");
        AddCategory("active", "cat_active");
        AddCategory("pending", "cat_pending");
        AddCategory("done", "cat_done");
        AddCategory("failed", "cat_failed");
        _categories.Add(new CategoryItem("header", L10n.T("cat_bytype"), isHeader: true));
        AddCategory("video", "cat_video");
        AddCategory("audio", "cat_audio");
        AddCategory("archive", "cat_archive");
        AddCategory("doc", "cat_doc");
        AddCategory("program", "cat_program");
        AddCategory("torrent", "cat_torrent");
        AddCategory("other", "cat_other");

        CategoryList.SelectedItem = _categories.FirstOrDefault(category => category.Key == selectKey)
                                    ?? _categories[0];
        _syncingCategorySelection = false;
    }

    private void AddCategory(string key, string labelKey) =>
        _categories.Add(new CategoryItem(key, L10n.T(labelKey)));

    private void OnTaskAdded(object? sender, DownloadTask task) =>
        Dispatcher.InvokeAsync(() =>
        {
            var item = new TaskItemViewModel(task);
            _itemsById[task.Id] = item;
            _items.Insert(0, item);
            SyncVisible();
            UpdateStats();
        });

    /// <summary>
    /// 任务有变化：只登记，不立刻刷 UI。一个 20 连接的下载一秒能发几十次进度，
    /// 每次都 InvokeAsync 进 UI 线程再整行重绑 + 重算统计，列表一多就会卡。
    /// </summary>
    private void OnTaskChanged(object? sender, DownloadTask task)
    {
        _dirtyTasks.Add(task.Id);
        EnsureUiPump();
    }

    /// <summary>懒启动合并刷新定时器（80ms 一次，用户看不出来，但少了 90% 的重绑）。</summary>
    private void EnsureUiPump()
    {
        if (_uiPump is null)
        {
            _uiPump = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(80)
            };
            _uiPump.Tick += (_, _) => PumpTaskRefreshes();
        }

        if (!_uiPump.IsEnabled)
        {
            _uiPump.Start();
        }
    }

    private void PumpTaskRefreshes()
    {
        _uiPump?.Stop();
        if (_dirtyTasks.Count == 0)
        {
            return;
        }

        var ids = _dirtyTasks.ToArray();
        _dirtyTasks.Clear();

        var refreshed = false;
        foreach (var id in ids)
        {
            if (!_itemsById.TryGetValue(id, out var item))
            {
                continue;
            }

            item.Refresh();
            refreshed = true;

            // 状态跨界（例如下载中 → 已完成）可能改变归类，重新对齐可见列表。
            if (Matches(item) != _visible.Contains(item))
            {
                SyncVisible();
            }
        }

        if (refreshed)
        {
            UpdateStats();
        }
    }

    private void OnTaskRemoved(object? sender, DownloadTask task) =>
        Dispatcher.InvokeAsync(() =>
        {
            if (_itemsById.Remove(task.Id, out var item))
            {
                _items.Remove(item);
                _visible.Remove(item);
            }

            UpdateStats();
        });

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingCategorySelection || CategoryList.SelectedItem is not CategoryItem category)
        {
            return;
        }

        // 分组标题不可选，点了就退回上一项。
        if (category.IsHeader)
        {
            _syncingCategorySelection = true;
            CategoryList.SelectedItem = _categories.FirstOrDefault(item => item.Key == _category);
            _syncingCategorySelection = false;
            return;
        }

        _category = category.Key;
        SyncVisible();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _search = SearchBox.Text.Trim();
        SyncVisible();
    }

    /// <summary>按当前分类与搜索词判断某行是否可见。</summary>
    private bool Matches(TaskItemViewModel item)
    {
        var categoryOk = _category switch
        {
            "all" => true,
            "active" => item.StatusCategory == "active",
            "pending" => item.StatusCategory == "pending",
            "done" => item.StatusCategory == "done",
            "failed" => item.StatusCategory == "failed",
            _ => item.TypeCategory == _category
        };

        if (!categoryOk)
        {
            return false;
        }

        return _search.Length == 0 ||
               item.FileName.Contains(_search, StringComparison.OrdinalIgnoreCase) ||
               item.Url.Contains(_search, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>增量对齐可见列表：只动差异项，避免每次刷新都重建集合导致选中/滚动跳位。</summary>
    private void SyncVisible()
    {
        for (var index = _visible.Count - 1; index >= 0; index--)
        {
            if (!Matches(_visible[index]))
            {
                _visible.RemoveAt(index);
            }
        }

        var target = 0;
        foreach (var item in _items)
        {
            if (!Matches(item))
            {
                continue;
            }

            if (target < _visible.Count && _visible[target] == item)
            {
                target++;
                continue;
            }

            var existing = _visible.IndexOf(item);
            if (existing >= 0)
            {
                _visible.Move(existing, target);
            }
            else
            {
                _visible.Insert(target, item);
            }

            target++;
        }

        while (_visible.Count > target)
        {
            _visible.RemoveAt(_visible.Count - 1);
        }
    }

    private void UpdateStats()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var speed = 0d;
        var downloading = 0;

        foreach (var item in _items)
        {
            counts["all"] = counts.GetValueOrDefault("all") + 1;
            counts[item.StatusCategory] = counts.GetValueOrDefault(item.StatusCategory) + 1;
            counts[item.TypeCategory] = counts.GetValueOrDefault(item.TypeCategory) + 1;

            if (item.IsDownloading)
            {
                downloading++;
                speed += item.SpeedBytesPerSecond;
            }
        }

        foreach (var category in _categories)
        {
            if (!category.IsHeader)
            {
                category.Count = counts.GetValueOrDefault(category.Key);
            }
        }

        TotalSpeedText.Text = speed > 0 ? $"{FormatSpeed(speed)}/s" : "0 B/s";
        TaskCountText.Text = _items.Count == 0
            ? L10n.T("status_none")
            : L10n.T("status_summary", _items.Count, downloading, _visible.Count);
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        var units = new[] { "B", "KB", "MB", "GB" };
        var value = bytesPerSecond;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.0} {units[unit]}";
    }

    /// <summary>输入框为空时，自动填入剪贴板中有效的下载链接。</summary>
    private void FillFromClipboard()
    {
        try
        {
            if (!System.Windows.Clipboard.ContainsText())
            {
                return;
            }

            var text = System.Windows.Clipboard.GetText().Trim();

            // 同一链接只自动填入一次，避免下载后清空输入框又被填回。
            if (!IsDownloadLink(text) || string.Equals(text, _lastClipboardLink, StringComparison.Ordinal))
            {
                return;
            }

            _lastClipboardLink = text;

            if (!string.IsNullOrWhiteSpace(UrlBox.Text))
            {
                return;
            }

            UrlBox.Text = text;
            UrlBox.CaretIndex = text.Length;
        }
        catch (Exception)
        {
            // 剪贴板被其他程序占用时忽略。
        }
    }

    private static bool IsDownloadLink(string text)
    {
        if (text.Length is 0 or > 8192 || text.Contains('\r') || text.Contains('\n'))
        {
            return false;
        }

        if (text.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private void AddButton_Click(object sender, RoutedEventArgs e) => StartDownload();

    private void UrlBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            StartDownload();
        }
    }

    private void StartDownload()
    {
        var url = UrlBox.Text.Trim();
        if (url.Length == 0)
        {
            UrlBox.Focus();
            return;
        }

        try
        {
            // 下载前先做一次轻量体检：命中第三方下载站时让用户确认。
            if (_manager.Settings.WarnBundledSoftware)
            {
                var risk = InstallerAdvisor.AnalyzeUrl(url);
                if (risk.ShouldWarn && !ConfirmInstallerRisk(risk))
                {
                    return;
                }
            }

            _manager.Enqueue(url);
            UrlBox.Clear();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, L10n.T("msg_create_failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>下载前提示：列出命中的证据，用户确认后才继续。</summary>
    private bool ConfirmInstallerRisk(InstallerRiskReport risk)
    {
        var body = string.Join("\n· ", risk.Details()) + "\n\n" + L10n.T("risk_pre_body");
        var result = System.Windows.MessageBox.Show(
            this,
            body,
            L10n.T("risk_pre_title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    /// <summary>下载完成后体检出风险：提醒安装时取消捆绑项，并可直接打开文件所在目录。</summary>
    private void OnInstallerRiskDetected(object? sender, DownloadTask task) =>
        Dispatcher.InvokeAsync(() =>
        {
            if (!_manager.Settings.WarnBundledSoftware || task.Risk is not { ShouldWarn: true } risk)
            {
                return;
            }

            var body = string.Join("\n· ", risk.Details()) + "\n\n" + L10n.T("risk_post_body");
            var result = System.Windows.MessageBox.Show(
                this,
                body,
                L10n.T("risk_post_title"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            ShellReveal.Reveal(task.FilePath, this);
        });

    private void BatchButton_Click(object sender, RoutedEventArgs e)
    {
        var window = new LinkGrabberWindow(_manager) { Owner = this };
        window.ShowDialog();
    }

    private void VideoButton_Click(object sender, RoutedEventArgs e)
    {
        var window = new VideoGrabWindow(_manager.DefaultSaveDirectory, _manager.Settings.ProxyUrl) { Owner = this };
        window.ShowDialog();
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is { } item)
        {
            PauseItem(item);
        }
    }

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is { } item)
        {
            _manager.Resume(item.Id);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is not { } item)
        {
            return;
        }

        var result = System.Windows.MessageBox.Show(
            this,
            L10n.T("msg_cancel_body", item.FileName),
            L10n.T("msg_cancel_title"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.OK)
        {
            _manager.Cancel(item.Id);
        }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is { } item)
        {
            OpenItem(item);
        }
    }

    private void TaskList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TaskList.SelectedItem is TaskItemViewModel item)
        {
            OpenItem(item);
        }
    }

    /// <summary>打开任务路径：普通下载为文件，磁力任务为保存目录。</summary>
    private void OpenItem(TaskItemViewModel item)
    {
        if (!item.IsFileAvailable)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(item.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, L10n.T("msg_open_failed"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(_manager.Settings) { Owner = this };
        if (window.ShowDialog() == true)
        {
            _manager.ApplySettings(window.Result);
            L10n.Set(window.Result.Language);
            ThemeManager.Apply(window.Result.Theme);
            ApplyLanguage();
            SavePathText.Text = _manager.DefaultSaveDirectory;
        }
    }

    /// <summary>全局设置里的保存目录变化后，刷新界面上的提示文本。</summary>
    public void RefreshSavePath() => SavePathText.Text = _manager.DefaultSaveDirectory;

    private void OpenFolder_Click(object sender, RoutedEventArgs e) =>
        ShellReveal.Reveal(_manager.DefaultSaveDirectory, this);

    private void CopyToken_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(TokenText.Text);
        }
        catch (Exception)
        {
            // 剪贴板被其他程序占用时忽略，用户可以手动选择复制。
        }
    }

    private static TaskItemViewModel? GetItem(object sender) =>
        (sender as FrameworkElement)?.DataContext as TaskItemViewModel;

    /// <summary>右键时选中鼠标所在的行，再弹出上下文菜单。</summary>
    private void TaskList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(TaskList, e.OriginalSource as DependencyObject) is System.Windows.Controls.ListViewItem row)
        {
            row.IsSelected = true;
        }
    }

    /// <summary>按任务状态启用/禁用右键菜单项。</summary>
    private void TaskContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        var item = TaskList.SelectedItem as TaskItemViewModel;
        var has = item is not null;

        InspectMenu.IsEnabled = has && item!.ConnectionText != "--";
        OpenFileMenu.IsEnabled = has && item!.IsFileAvailable;
        OpenFolderMenu.IsEnabled = has;
        CopyUrlMenu.IsEnabled = has;
        CopyPathMenu.IsEnabled = has;
        PauseMenu.IsEnabled = has && item!.CanPause;
        ResumeMenu.IsEnabled = has && item!.CanResume;
        RestartMenu.IsEnabled = has && item!.CanRestart;
        PriorityHighMenu.IsEnabled = has && item!.Priority > DownloadTask.HighPriority;
        PriorityNormalMenu.IsEnabled = has && item!.Priority != DownloadTask.NormalPriority;
        RemoveMenu.IsEnabled = has;
        RemoveWithFileMenu.IsEnabled = has;
        ConnMenu.IsEnabled = has;

        var limit = has ? ConnectionLimit(item!.Id) : 0;
        ConnFollowMenu.IsChecked = limit == 0;
        Conn4Menu.IsChecked = limit == 4;
        Conn8Menu.IsChecked = limit == 8;
        Conn16Menu.IsChecked = limit == 16;
        Conn32Menu.IsChecked = limit == 32;
        Conn64Menu.IsChecked = limit == 64;
    }

    private int ConnectionLimit(string taskId) =>
        _manager.Tasks.FirstOrDefault(task => task.Id == taskId)?.ConnectionLimit ?? 0;

    private void CtxInspect_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is not TaskItemViewModel item)
        {
            return;
        }

        var window = new DownloadInspectorWindow(_manager, item.Id, item.FileName) { Owner = this };
        window.Show();
    }

    private void CtxConnection_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is not TaskItemViewModel item || sender is not MenuItem menu)
        {
            return;
        }

        var raw = menu.Tag?.ToString();
        var limit = int.TryParse(raw, out var parsed) ? parsed : 0;
        _manager.SetConnectionLimit(item.Id, limit);

        var note = limit == 0 ? L10n.T("msg_conn_follow") : L10n.T("msg_conn_n", limit);
        System.Windows.MessageBox.Show(
            this,
            $"{note}\n{L10n.T("msg_conn_note")}",
            L10n.T("msg_conn_title"),
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void CtxOpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is TaskItemViewModel item)
        {
            OpenItem(item);
        }
    }

    private void CtxOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is not TaskItemViewModel item)
        {
            return;
        }

        ShellReveal.Reveal(item.FilePath, this);
    }

    private void CtxCopyUrl_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is TaskItemViewModel item)
        {
            TryCopy(item.Url);
        }
    }

    private void CtxCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is TaskItemViewModel item)
        {
            TryCopy(item.FilePath);
        }
    }

    private void CtxPriorityHigh_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is TaskItemViewModel item)
        {
            _manager.SetPriority(item.Id, DownloadTask.HighPriority);
        }
    }

    private void CtxPriorityNormal_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is TaskItemViewModel item)
        {
            _manager.SetPriority(item.Id, DownloadTask.NormalPriority);
        }
    }

    private void CtxPause_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is TaskItemViewModel item)
        {
            PauseItem(item);
        }
    }

    /// <summary>
    /// 暂停任务。服务器不支持 Range 时无法断点续传，继续只能从头下载，先提示用户。
    /// </summary>
    private void PauseItem(TaskItemViewModel item)
    {
        if (item.IsDownloading && !item.IsResumable)
        {
            var result = System.Windows.MessageBox.Show(
                this,
                L10n.T("format_note"),
                L10n.T("msg_pause_title"),
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Cancel);

            if (result != MessageBoxResult.OK)
            {
                return;
            }
        }

        _manager.Pause(item.Id);
    }

    private void CtxResume_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is TaskItemViewModel item)
        {
            _manager.Resume(item.Id);
        }
    }

    private void CtxRestart_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is TaskItemViewModel item)
        {
            _manager.Restart(item.Id);
        }
    }

    private void CtxRemove_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is TaskItemViewModel item)
        {
            _manager.Remove(item.Id, deleteFiles: false);
        }
    }

    private void CtxRemoveWithFile_Click(object sender, RoutedEventArgs e)
    {
        if (TaskList.SelectedItem is not TaskItemViewModel item)
        {
            return;
        }

        var isDirectory = Directory.Exists(item.FilePath);
        var result = System.Windows.MessageBox.Show(
            this,
            L10n.T("msg_remove_body", isDirectory ? L10n.T("word_dir") : L10n.T("word_file"), item.FileName),
            L10n.T("msg_remove_title"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);

        if (result == MessageBoxResult.OK)
        {
            _manager.Remove(item.Id, deleteFiles: true);
        }
    }

    private static void TryCopy(string text)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
        }
        catch (Exception)
        {
            // 剪贴板被其他程序占用时忽略。
        }
    }
}
