using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using SwiftDL.Core;
using SwiftDL.Core.Localization;
using SwiftDL.Core.Models;
using SwiftDL.Core.Storage;

namespace SwiftDL.Desktop;

public partial class App : Application
{
    private DownloadManager? _manager;
    private DownloadDispatcher? _dispatcher;
    private CancellationTokenSource? _shutdown;

    public static string CurrentVersion
    {
        get
        {
            var version = typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);
            return $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    /// <summary>做跨平台版本时统一使用 Core 的本地化表。</summary>
    public static string T(string key, params object?[] args) => L10n.T(key, args);

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = AppSettings.LoadOrCreate();
            L10n.Set(settings.Language);
            RequestedThemeVariant = settings.Theme is "Dark" or "Midnight" ? ThemeVariant.Dark : ThemeVariant.Light;
            Directory.CreateDirectory(settings.SaveDirectory);

            var store = new DownloadStore(Path.Combine(AppSettings.DataDirectory, "swiftdl.db"));
            _dispatcher = new DownloadDispatcher(settings, store);
            _manager = new DownloadManager(_dispatcher, store, settings);

            _shutdown = new CancellationTokenSource();
            _ = Task.Run(() => _manager.RunAsync(_shutdown.Token));

            desktop.MainWindow = new MainWindow(_manager);
            desktop.ShutdownRequested += OnShutdownRequested;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e)
    {
        try
        {
            _shutdown?.Cancel();
            _manager?.ShutdownAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            _manager?.Dispose();
        }
        catch (Exception)
        {
            // 退出路径不阻塞窗口关闭。
        }
    }
}
