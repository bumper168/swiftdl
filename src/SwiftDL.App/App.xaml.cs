using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using SwiftDL.Core;
using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;
using SwiftDL.Core.Updates;

namespace SwiftDL.App;

public partial class App : System.Windows.Application
{
    private const string MutexName = @"Local\SwiftDL.SingleInstance";

    private readonly ConcurrentDictionary<string, DownloadStatus> _lastStatus = new();

    private Mutex? _mutex;
    private DownloadManager? _manager;
    private DownloadDispatcher? _dispatcher;
    private LocalApiHost? _apiHost;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private CancellationTokenSource? _shutdown;
    private DateTime _lastBalloonAt;
    private bool _exiting;
    private bool _trayHintShown;
    private bool _shutdownPrompting;
    private readonly object _shutdownLock = new();

    private HttpClient? _updateHttp;
    private DispatcherTimer? _updateTimer;
    private bool _updatePrompting;

    /// <summary>开发辅助：把设置窗口离屏渲染成 PNG，用来核对各主题下的文字对比度。</summary>
    private static void RenderSettingsShot(AppSettings settings, string path)
    {
        var window = new SettingsWindow(settings)
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -12000,
            Top = -12000
        };

        window.Show();
        window.UpdateLayout();

        var width = (int)Math.Ceiling(window.ActualWidth);
        var height = (int)Math.Ceiling(window.ActualHeight);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            width * 2, height * 2, 192, 192, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        window.Close();
    }

    /// <summary>开发用：离屏渲染主窗口，核对列表状态文案与配色（--render-main）。</summary>
    private static void RenderMainShot(AppSettings settings, string path, bool demo)
    {
        var store = new DownloadStore(Path.Combine(AppSettings.DataDirectory, "swiftdl.db"));
        var manager = new DownloadManager(new DownloadDispatcher(settings, store), store, settings);
        var window = new MainWindow(manager, EndpointInfo.LoadOrCreate())
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -12000,
            Top = -12000,
            Width = 1280,
            Height = 760
        };

        window.Show();
        if (demo)
        {
            // 模拟「已经离开队列、但服务器还没回数据」的一瞬间。
            window.AddDemoTaskForRender(DownloadStatus.Downloading, 0, 0, 0);
        }

        window.UpdateLayout();

        var width = (int)Math.Ceiling(window.ActualWidth);
        var height = (int)Math.Ceiling(window.ActualHeight);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            width * 2, height * 2, 192, 192, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        window.Close();
    }

    /// <summary>当前程序版本（0.6.0 这类三段式），用于与 GitHub Release 比较。</summary>
    public static string CurrentVersion
    {
        get
        {
            var version = typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);
            return $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, MutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            // 浏览器在客户端已运行时通过协议唤起，把链接转交给已运行的实例。
            ForwardProtocolRequest(e.Args);
            Shutdown();
            return;
        }

        // 关窗后继续在托盘运行，只有显式退出才结束进程。
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // 注册 swiftdl:// 协议与 .torrent 右键菜单，浏览器/资源管理器可直接唤起本应用。
        SwiftDLProtocol.Register();
        SwiftDLProtocol.RegisterTorrentContextMenu();

        var pendingRequest = SwiftDLProtocol.Parse(e.Args);
        var torrentFile = GetTorrentArgument(e.Args);
        // 开机自启时使用 --tray 静默启动，只显示托盘图标。
        var startHidden = e.Args.Any(arg => arg.Equals("--tray", StringComparison.OrdinalIgnoreCase));

        var settings = AppSettings.LoadOrCreate();
        L10n.Set(settings.Language);
        ThemeManager.Apply(settings.Theme);
        Directory.CreateDirectory(settings.SaveDirectory);

        // 开发用：离屏渲染设置窗口做配色核对（--render-settings=<png>）。
        if (e.Args.FirstOrDefault(arg => arg.StartsWith("--render-settings=", StringComparison.OrdinalIgnoreCase)) is { } renderArg)
        {
            RenderSettingsShot(settings, renderArg["--render-settings=".Length..]);
            Shutdown();
            return;
        }

        // 开发用：离屏渲染主窗口做界面核对（--render-main=<png>，加 --render-demo 放一条「连接中」演示任务）。
        if (e.Args.FirstOrDefault(arg => arg.StartsWith("--render-main=", StringComparison.OrdinalIgnoreCase)) is { } renderMainArg)
        {
            RenderMainShot(
                settings,
                renderMainArg["--render-main=".Length..],
                e.Args.Any(arg => arg.Equals("--render-demo", StringComparison.OrdinalIgnoreCase)));
            Shutdown();
            return;
        }

        var store = new DownloadStore(Path.Combine(AppSettings.DataDirectory, "swiftdl.db"));
        _dispatcher = new DownloadDispatcher(settings, store);
        _manager = new DownloadManager(_dispatcher, store, settings);
        var endpoint = EndpointInfo.LoadOrCreate();

        _shutdown = new CancellationTokenSource();

        _window = new MainWindow(_manager, endpoint);
        _window.Closing += OnMainWindowClosing;
        if (!startHidden)
        {
            _window.Show();
        }

        _tray = new TrayIcon(ShowMainWindow, ExitApplication);
        _manager.TaskChanged += OnTaskChanged;

        // 窗口创建完成后再启动调度，确保恢复的任务能正常通知到界面。
        _ = Task.Run(() => _manager.RunAsync(_shutdown.Token));

        _apiHost = new LocalApiHost(_manager, endpoint, ConfirmDownload);
        _ = StartApiHostAsync(_apiHost);

        StartUpdateScheduler();

        if (pendingRequest is not null)
        {
            // 窗口与调度器就绪后，按与扩展提交相同的流程弹出确认窗口。
            Dispatcher.BeginInvoke(new Action(() => HandleProtocolRequest(pendingRequest)));
        }

        if (torrentFile is not null)
        {
            Dispatcher.BeginInvoke(new Action(() => HandleTorrentFile(torrentFile)));
        }
    }

    private static string? GetTorrentArgument(string[] args)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (args[index].Equals("--torrent", StringComparison.OrdinalIgnoreCase))
            {
                return args[index + 1];
            }
        }

        return null;
    }

    /// <summary>处理资源管理器右键提交的本地 .torrent 文件。</summary>
    private void HandleTorrentFile(string torrentFile)
    {
        if (_manager is null || !File.Exists(torrentFile))
        {
            return;
        }

        var target = ConfirmDownload(torrentFile, Path.GetFileName(torrentFile));
        if (target is null)
        {
            return;
        }

        try
        {
            _manager.EnqueueTorrentFile(torrentFile, target);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "无法创建任务",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>处理浏览器通过 swiftdl:// 协议提交的下载请求。</summary>
    private void HandleProtocolRequest(ProtocolRequest request)
    {
        if (_manager is null)
        {
            return;
        }

        var path = ConfirmDownload(request.Url, null);
        if (path is null)
        {
            return;
        }

        try
        {
            var headers = string.IsNullOrEmpty(request.Referer)
                ? null
                : new Dictionary<string, string> { ["referer"] = request.Referer };
            _manager.EnqueueAt(request.Url, path, headers);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "无法创建任务",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>第二个实例把协议链接或种子文件转发给已运行的实例，由它弹出确认窗口。</summary>
    private static void ForwardProtocolRequest(string[] args)
    {
        var torrentFile = GetTorrentArgument(args);
        if (torrentFile is not null)
        {
            PostToRunningInstance("/api/torrent", new { path = torrentFile });
            return;
        }

        var request = SwiftDLProtocol.Parse(args);
        if (request is null)
        {
            System.Windows.MessageBox.Show("SwiftDL 已在运行，请查看任务栏托盘图标。", "SwiftDL",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        PostToRunningInstance("/api/download", new
        {
            url = request.Url,
            fileName = (string?)null,
            headers = string.IsNullOrEmpty(request.Referer)
                ? null
                : new Dictionary<string, string> { ["referer"] = request.Referer }
        });
    }

    /// <summary>把请求转交给已运行实例的本地 API（带配对码）。</summary>
    private static void PostToRunningInstance(string path, object payload)
    {
        try
        {
            var endpoint = EndpointInfo.LoadOrCreate();
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(1) };
            using var content = new StringContent(
                JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var message = new HttpRequestMessage(
                HttpMethod.Post,
                $"http://127.0.0.1:{endpoint.Port}{path}")
            {
                Content = content
            };
            message.Headers.Add("X-SwiftDL-Token", endpoint.Token);
            client.Send(message);
        }
        catch (Exception)
        {
            // 已运行实例暂时不可达时忽略，用户仍可手动添加。
        }
    }

    /// <summary>浏览器扩展提交下载时弹窗确认，可在开始前修改保存位置。</summary>
    private string? ConfirmDownload(string url, string? fileName)
    {
        if (_window is null || _manager is null)
        {
            return null;
        }

        try
        {
            return _window.Dispatcher.Invoke(() =>
            {
                ShowMainWindow();

                var isTorrent = TorrentDownloadService.IsTorrentUrl(url);
                var suggested = _manager.GetSuggestedPath(url, fileName);
                var window = new DownloadConfirmWindow(url, fileName, isTorrent, suggested)
                {
                    Owner = _window
                };

                if (window.ShowDialog() != true || window.ResultPath is null)
                {
                    return null;
                }

                if (window.RememberPath)
                {
                    RememberSaveDirectory(window.ResultPath, isTorrent);
                }

                return window.ResultPath;
            });
        }
        catch (Exception)
        {
            // 界面正在退出时无法弹窗，按取消处理。
            return null;
        }
    }

    /// <summary>勾选「以后都保存到此位置」后，把该目录同步回全局设置。</summary>
    private void RememberSaveDirectory(string path, bool isTorrent)
    {
        if (_manager is null)
        {
            return;
        }

        var directory = Path.GetDirectoryName(
            isTorrent
                ? path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                : path);

        if (string.IsNullOrEmpty(directory) ||
            string.Equals(directory, _manager.Settings.SaveDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var current = _manager.Settings;
        _manager.ApplySettings(new AppSettings
        {
            SaveDirectory = directory,
            MaxConcurrentTasks = current.MaxConcurrentTasks,
            ConnectionsPerTask = current.ConnectionsPerTask,
            AutoResumeOnStartup = current.AutoResumeOnStartup,
            SpeedLimitKBps = current.SpeedLimitKBps,
            UploadLimitKBps = current.UploadLimitKBps,
            SeedAfterDownload = current.SeedAfterDownload,
            TrackerAcceleration = current.TrackerAcceleration,
            ProxyUrl = current.ProxyUrl,
            Theme = current.Theme,
            Language = current.Language,
            ShutdownWhenDone = current.ShutdownWhenDone,
            UpdateCheckEnabled = current.UpdateCheckEnabled,
            SkippedVersion = current.SkippedVersion
        });

        _window?.RefreshSavePath();
    }

    private async Task StartApiHostAsync(LocalApiHost host)
    {
        try
        {
            await host.StartAsync(_shutdown?.Token ?? CancellationToken.None);
        }
        catch (Exception ex)
        {
            // 端口被占用等情况：手动下载仍可用，只关闭浏览器接管。
            Dispatcher.Invoke(() => _tray?.ShowBalloon(
                "本地服务启动失败",
                $"{ex.Message}（浏览器自动捕获暂不可用）"));
        }
    }

    /// <summary>启动 12 秒后检查一次，之后每 24 小时检查一次（可在设置里关闭）。</summary>
    private void StartUpdateScheduler()
    {
        if (_manager is null || !_manager.Settings.UpdateCheckEnabled)
        {
            return;
        }

        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer!.Stop();
            _updateTimer.Interval = TimeSpan.FromHours(24);
            _updateTimer.Start();
            await CheckForUpdatesAsync(false);
        };
        _updateTimer.Start();
    }

    /// <summary>检查 GitHub 最新 Release；有新版本时弹提示窗。manual 为 true 时无更新也会给出提示。</summary>
    public async Task CheckForUpdatesAsync(bool manual, Window? owner = null)
    {
        if (_manager is null || _updatePrompting)
        {
            return;
        }

        if (!manual && !_manager.Settings.UpdateCheckEnabled)
        {
            return;
        }

        _updatePrompting = true;
        try
        {
            _updateHttp?.Dispose();
            _updateHttp = Core.Net.HttpClientFactory.Create(_manager.Settings.ProxyUrl, TimeSpan.FromSeconds(20));
            var checker = new UpdateChecker(_updateHttp, CurrentVersion);
            var release = await checker.CheckAsync(CurrentVersion);

            if (release is null)
            {
                if (manual)
                {
                    System.Windows.MessageBox.Show(
                        owner ?? _window,
                        L10n.T("upd_latest", $"v{CurrentVersion}"),
                        L10n.T("upd_title"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

                return;
            }

            if (!manual && string.Equals(release.Version, _manager.Settings.SkippedVersion, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var window = new UpdateWindow(
                release,
                CurrentVersion,
                progress => DownloadAndApplyUpdateAsync(release, progress));

            if (owner is not null)
            {
                window.Owner = owner;
            }
            else if (_window is { IsVisible: true })
            {
                window.Owner = _window;
            }
            else
            {
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            var updated = window.ShowDialog() == true;
            if (window.SkipRequested)
            {
                _manager.SetSkippedVersion(release.Version);
            }

            if (updated)
            {
                // 安装程序/替换脚本已启动，主进程退出后由它们接管文件。
                _exiting = true;
                _shutdown?.Cancel();
                Shutdown();
            }
        }
        catch (Exception ex)
        {
            if (manual)
            {
                System.Windows.MessageBox.Show(
                    owner ?? _window,
                    L10n.T("upd_failed", ex.Message),
                    L10n.T("upd_title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        finally
        {
            _updatePrompting = false;
        }
    }

    /// <summary>下载更新包；安装包直接拉起，zip 交给等待进程退出的替换脚本。</summary>
    private async Task<string> DownloadAndApplyUpdateAsync(UpdateRelease release, IProgress<double> progress)
    {
        var asset = UpdateChecker.SelectAsset(release)
            ?? throw new InvalidOperationException(L10n.T("upd_failed", "no asset"));

        // 只从 GitHub 的发布域名下载：地址被换成别的主机就不装。
        if (!UpdateTrust.IsTrustedUrl(asset.Url, out var urlReason))
        {
            throw new InvalidOperationException(L10n.T("upd_failed", urlReason));
        }

        _updateHttp ??= new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SwiftDL",
            "updates");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, UpdateTrust.SafeFileName(asset.Name));

        using var response = await _updateHttp.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        var total = asset.Size > 0 ? asset.Size : response.Content.Headers.ContentLength ?? 0;
        var received = 0L;
        var lastReport = DateTime.UtcNow;

        await using (var input = await response.Content.ReadAsStreamAsync())
        await using (var output = File.Create(file))
        {
            var buffer = new byte[128 * 1024];
            while (true)
            {
                var read = await input.ReadAsync(buffer);
                if (read <= 0)
                {
                    break;
                }

                await output.WriteAsync(buffer.AsMemory(0, read));
                received += read;

                if (total > 0 && (DateTime.UtcNow - lastReport).TotalMilliseconds >= 250)
                {
                    lastReport = DateTime.UtcNow;
                    progress.Report(received * 100.0 / total);
                }
            }
        }

        if (total > 0 && new FileInfo(file).Length != total)
        {
            throw new InvalidOperationException($"size mismatch: {new FileInfo(file).Length}/{total}");
        }

        // 签名校验：包名.sig 是用发布私钥签的 SHA-256 摘要。取不到或验不过，一律不执行。
        var digest = UpdateTrust.HashFile(file);
        string? signatureText = null;
        try
        {
            using var sigResponse = await _updateHttp.GetAsync(asset.Url + ".sig");
            if (sigResponse.IsSuccessStatusCode)
            {
                signatureText = await sigResponse.Content.ReadAsStringAsync();
            }
        }
        catch (Exception)
        {
            // 拿不到签名按「未签名」处理，下面会拒绝安装。
        }

        if (!UpdateTrust.VerifyDigest(digest, signatureText))
        {
            try
            {
                File.Delete(file);
            }
            catch
            {
                // 删不掉也不影响：反正不会被执行。
            }

            throw new InvalidOperationException(L10n.T(
                "upd_failed",
                signatureText is null
                    ? "该版本未提供签名，已拒绝自动安装"
                    : "更新包签名校验失败，文件可能被替换"));
        }

        if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            return L10n.T("upd_ready");
        }

        // zip：写一个等待主进程退出的替换脚本，解压覆盖后重启。
        var script = Path.Combine(directory, "apply-update.ps1");
        await File.WriteAllTextAsync(script, ApplyUpdateScript, new UTF8Encoding(false));
        var exe = Path.Combine(AppContext.BaseDirectory, "SwiftDL.App.exe");
        var arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"" +
                        $" -ProcessId {Environment.ProcessId} -Zip \"{file}\" -Target \"{AppContext.BaseDirectory.TrimEnd('\\')}\" -Exe \"{exe}\"";

        Process.Start(new ProcessStartInfo("powershell.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });

        return L10n.T("upd_ready");
    }

    /// <summary>纯 ASCII 的替换脚本：等主进程退出 → 解压 zip → 覆盖到程序目录 → 重新启动。</summary>
    private const string ApplyUpdateScript = """
        param([int]$ProcessId, [string]$Zip, [string]$Target, [string]$Exe)
        $ErrorActionPreference = 'SilentlyContinue'
        for ($i = 0; $i -lt 240; $i++) {
            if (-not (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { break }
            Start-Sleep -Milliseconds 500
        }
        $tmp = Join-Path $env:TEMP ('swiftdl_update_' + [guid]::NewGuid().ToString('N'))
        Expand-Archive -Path $Zip -DestinationPath $tmp -Force
        $inner = Get-ChildItem $tmp -Directory | Select-Object -First 1
        if ($inner) { $src = $inner.FullName } else { $src = $tmp }
        Copy-Item (Join-Path $src '*') $Target -Recurse -Force
        Remove-Item $tmp -Recurse -Force
        Start-Process -FilePath $Exe
        """;

    private void ShowMainWindow()
    {
        if (_window is null)
        {
            return;
        }

        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
    }

    private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting)
        {
            return;
        }

        e.Cancel = true;
        _window?.Hide();

        if (!_trayHintShown)
        {
            _trayHintShown = true;
            _tray?.ShowBalloon("SwiftDL 仍在后台运行", "关闭窗口不会中断下载，点击托盘图标可重新打开。");
        }
    }

    /// <summary>完成/失败时弹托盘气泡，2 秒内只提示一次，避免批量任务刷屏。</summary>
    private void OnTaskChanged(object? sender, DownloadTask task)
    {
        var previous = _lastStatus.GetOrAdd(task.Id, _ => DownloadStatus.Queued);
        if (previous == task.Status)
        {
            return;
        }

        _lastStatus[task.Id] = task.Status;

        if (task.Status is not (DownloadStatus.Completed or DownloadStatus.Failed))
        {
            return;
        }

        if (task.Status == DownloadStatus.Completed)
        {
            MaybePromptShutdown(task);
        }

        var now = DateTime.UtcNow;
        if ((now - _lastBalloonAt).TotalSeconds < 2)
        {
            return;
        }

        _lastBalloonAt = now;

        var failed = task.Status == DownloadStatus.Failed;
        var title = failed ? "下载失败" : "下载完成";
        var text = failed
            ? $"{task.FileName}：{task.ErrorMessage ?? "未知错误"}"
            : task.FileName;

        Dispatcher.Invoke(() => _tray?.ShowBalloon(title, text, failed));
    }

    /// <summary>
    /// 勾选「全部任务结束后自动关机」时，等队列清空后弹窗确认再执行，避免误关。
    /// 关机前有 60 秒缓冲，随时可以在命令行执行 shutdown /a 撤销。
    /// </summary>
    private void MaybePromptShutdown(DownloadTask task)
    {
        if (_manager is null || !_manager.Settings.ShutdownWhenDone || _shutdownPrompting)
        {
            return;
        }

        lock (_shutdownLock)
        {
            if (_shutdownPrompting)
            {
                return;
            }

            var tasks = _manager.Tasks;
            if (tasks.Any(item => item.Status is DownloadStatus.Queued or DownloadStatus.Downloading))
            {
                return;
            }

            if (!tasks.Any(item => item.Status == DownloadStatus.Completed))
            {
                return;
            }

            _shutdownPrompting = true;
        }

        Dispatcher.Invoke(() =>
        {
            try
            {
                var result = System.Windows.MessageBox.Show(
                    _window!,
                    "全部任务已下载完成，是否在 60 秒后自动关机？\n（如果改变主意，可在命令行执行 shutdown /a 取消）",
                    "自动关机",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question,
                    MessageBoxResult.No);

                if (result == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 60")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                }
            }
            finally
            {
                _shutdownPrompting = false;
            }
        });
    }

    private async void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;

        if (_manager is not null)
        {
            _manager.TaskChanged -= OnTaskChanged;
        }

        _tray?.Dispose();
        _tray = null;
        _shutdown?.Cancel();

        if (_apiHost is not null)
        {
            await _apiHost.StopAsync();
        }

        // 退出前把运行中的任务转为暂停并落盘断点，下次启动可继续。
        if (_manager is not null)
        {
            await _manager.ShutdownAsync(TimeSpan.FromSeconds(5));
        }

        _dispatcher?.Dispose();
        _window?.Close();
        Shutdown();
    }
}
