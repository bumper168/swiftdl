using System.Text.Json;

namespace SwiftDL.Core.Models;

/// <summary>应用设置，持久化在 %APPDATA%\SwiftDL\settings.json。</summary>
public sealed class AppSettings
{
    /// <summary>连接数硬上限：单个任务最多开这么多条连接（对标 MDM 的 128）。</summary>
    public const int ConnectionLimit = 128;
    public const int MaxConcurrentLimit = 16;

    public string SaveDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Downloads",
        "SwiftDL");

    /// <summary>全局同时下载的任务数。</summary>
    public int MaxConcurrentTasks { get; set; } = 3;

    /// <summary>单任务用于分段下载的连接数。</summary>
    public int ConnectionsPerTask { get; set; } = 8;

    /// <summary>应用启动后自动恢复上次未完成的暂停任务。</summary>
    public bool AutoResumeOnStartup { get; set; } = true;

    /// <summary>全局限速（KB/s），0 表示不限速。HTTP 与 BT 各自独立应用该上限。</summary>
    public int SpeedLimitKBps { get; set; }

    /// <summary>BT 上传限速（KB/s），0 表示不限速。</summary>
    public int UploadLimitKBps { get; set; }

    /// <summary>BT 任务完成后继续做种（保留到本次运行结束）。</summary>
    public bool SeedAfterDownload { get; set; }

    /// <summary>BT 公共 Tracker 加速：自动补充公共 Tracker，增加可连接的 peer 数量。</summary>
    public bool TrackerAcceleration { get; set; } = true;

    /// <summary>HTTP 代理地址（如 http://127.0.0.1:7890 或 socks5://127.0.0.1:1080），留空表示跟随系统设置。</summary>
    public string ProxyUrl { get; set; } = string.Empty;

    /// <summary>界面主题：Light / Dark / Midnight / Sand，未知值回退浅色。</summary>
    public string Theme { get; set; } = "Light";

    /// <summary>界面语言：zh-CN / en / ru / fr / de / ar / es / pt，未知值回退简体中文。</summary>
    public string Language { get; set; } = "zh-CN";

    /// <summary>所有任务结束后自动关机（会先弹窗确认）。</summary>
    public bool ShutdownWhenDone { get; set; }

    /// <summary>启动后自动检查 GitHub Release 是否有新版本。</summary>
    public bool UpdateCheckEnabled { get; set; } = true;

    /// <summary>用户点过“跳过此版本”的版本号，该版本不再提示。</summary>
    public string SkippedVersion { get; set; } = string.Empty;

    /// <summary>下载安装包时提醒捆绑软件风险（下载前按下载站判断，下载后按文件体检）。</summary>
    public bool WarnBundledSoftware { get; set; } = true;

    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SwiftDL");

    private static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public static AppSettings LoadOrCreate()
    {
        Directory.CreateDirectory(DataDirectory);

        try
        {
            if (File.Exists(SettingsFile))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile));
                if (settings is not null)
                {
                    settings.Normalize();
                    return settings;
                }
            }
        }
        catch (Exception)
        {
            // 配置损坏时使用默认值。
        }

        var defaults = new AppSettings();
        defaults.Save();
        return defaults;
    }

    public void Save()
    {
        Normalize();
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(
            SettingsFile,
            JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(SaveDirectory))
        {
            SaveDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads",
                "SwiftDL");
        }

        MaxConcurrentTasks = Math.Clamp(MaxConcurrentTasks, 1, MaxConcurrentLimit);
        ConnectionsPerTask = Math.Clamp(ConnectionsPerTask, 1, ConnectionLimit);
        SpeedLimitKBps = Math.Clamp(SpeedLimitKBps, 0, 1024 * 1024);
        UploadLimitKBps = Math.Clamp(UploadLimitKBps, 0, 1024 * 1024);

        ProxyUrl = (ProxyUrl ?? string.Empty).Trim();
        SkippedVersion = (SkippedVersion ?? string.Empty).Trim();
        Theme = Theme?.Trim() switch
        {
            "Dark" => "Dark",
            "Midnight" => "Midnight",
            "Sand" => "Sand",
            _ => "Light"
        };

        Language = (Language ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "en" => "en",
            "ru" => "ru",
            "fr" => "fr",
            "de" => "de",
            "ar" => "ar",
            "es" => "es",
            "pt" => "pt",
            _ => "zh-CN"
        };
    }
}
