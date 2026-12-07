using System.IO;
using System.Windows;
using SwiftDL.Core.Models;

namespace SwiftDL.App;

public partial class SettingsWindow : Window
{
    public SettingsWindow(AppSettings current)
    {
        InitializeComponent();

        Result = new AppSettings
        {
            SaveDirectory = current.SaveDirectory,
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
        };

        SaveDirBox.Text = current.SaveDirectory;
        ConcurrentBox.Text = current.MaxConcurrentTasks.ToString();
        ConnectionsBox.Text = current.ConnectionsPerTask.ToString();
        SpeedLimitBox.Text = current.SpeedLimitKBps.ToString();
        UploadLimitBox.Text = current.UploadLimitKBps.ToString();
        AutoResumeBox.IsChecked = current.AutoResumeOnStartup;
        SeedBox.IsChecked = current.SeedAfterDownload;
        TrackerAccelBox.IsChecked = current.TrackerAcceleration;
        ProxyBox.Text = current.ProxyUrl;
        ShutdownBox.IsChecked = current.ShutdownWhenDone;
        BundledWarnBox.IsChecked = current.WarnBundledSoftware;
        UpdateCheckBox.IsChecked = current.UpdateCheckEnabled;

        ThemeBox.ItemsSource = ThemeManager.Themes.Select(theme => theme.Name).ToList();
        var themeIndex = Array.FindIndex(
            ThemeManager.Themes,
            theme => string.Equals(theme.Id, current.Theme, StringComparison.OrdinalIgnoreCase));
        ThemeBox.SelectedIndex = themeIndex >= 0 ? themeIndex : 0;

        LanguageBox.ItemsSource = L10n.Languages.Select(language => language.Name).ToList();
        var languageIndex = Array.FindIndex(
            L10n.Languages,
            language => language.Id == L10n.Normalize(current.Language));
        LanguageBox.SelectedIndex = languageIndex >= 0 ? languageIndex : 0;

        ApplyLanguage();
    }

    public AppSettings Result { get; }

    /// <summary>按当前界面语言重设窗口文本。</summary>
    public void ApplyLanguage()
    {
        Title = L10n.T("set_title");
        L10n.ApplyFlow(this);

        SaveDirLabel.Text = L10n.T("set_savedir");
        BrowseButton.Content = L10n.T("browse");
        ConcurrentLabel.Text = L10n.T("set_concurrent");
        ConnectionsLabel.Text = L10n.T("set_connections");
        SpeedLimitLabel.Text = L10n.T("set_downlimit");
        UploadLimitLabel.Text = L10n.T("set_uplimit");
        LimitHint.Text = L10n.T("set_limit_hint");
        AutoResumeBox.Content = L10n.T("set_autoresume");
        SeedBox.Content = L10n.T("set_seed");
        TrackerAccelBox.Content = L10n.T("set_tracker");
        ShutdownBox.Content = L10n.T("set_shutdown");
        BundledWarnBox.Content = L10n.T("risk_setting");
        ProxyLabel.Text = L10n.T("set_proxy");
        ProxyHint.Text = L10n.T("set_proxy_hint");
        ThemeLabel.Text = L10n.T("set_theme");
        LanguageLabel.Text = L10n.T("set_language");
        NoteText.Text = L10n.T("set_note");
        UpdateCheckBox.Content = L10n.T("set_update_enabled");
        CheckNowButton.Content = L10n.T("set_check_now");
        UpdateHint.Text = L10n.T("set_update_hint");
        SaveButton.Content = L10n.T("save");
        CancelButton.Content = L10n.T("cancel");
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = L10n.T("set_savedir"),
            InitialDirectory = Directory.Exists(SaveDirBox.Text) ? SaveDirBox.Text : Result.SaveDirectory
        };

        if (dialog.ShowDialog(this) == true)
        {
            SaveDirBox.Text = dialog.FolderName;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var directory = SaveDirBox.Text.Trim();
        if (directory.Length == 0)
        {
            ShowWarning(L10n.T("set_warn_dir"));
            return;
        }

        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex)
        {
            ShowWarning(L10n.T("set_warn_bad_dir", ex.Message));
            return;
        }

        if (!int.TryParse(ConcurrentBox.Text.Trim(), out var concurrent) || concurrent < 1)
        {
            ShowWarning(L10n.T("set_warn_concurrent"));
            return;
        }

        if (!int.TryParse(ConnectionsBox.Text.Trim(), out var connections) || connections < 1)
        {
            ShowWarning(L10n.T("set_warn_connections"));
            return;
        }

        if (!int.TryParse(SpeedLimitBox.Text.Trim(), out var speedLimit) || speedLimit < 0)
        {
            ShowWarning(L10n.T("set_warn_down"));
            return;
        }

        if (!int.TryParse(UploadLimitBox.Text.Trim(), out var uploadLimit) || uploadLimit < 0)
        {
            ShowWarning(L10n.T("set_warn_up"));
            return;
        }

        Result.SaveDirectory = directory;
        Result.MaxConcurrentTasks = concurrent;
        Result.ConnectionsPerTask = connections;
        Result.AutoResumeOnStartup = AutoResumeBox.IsChecked == true;
        Result.SpeedLimitKBps = speedLimit;
        Result.UploadLimitKBps = uploadLimit;
        Result.SeedAfterDownload = SeedBox.IsChecked == true;
        Result.TrackerAcceleration = TrackerAccelBox.IsChecked == true;
        Result.ProxyUrl = ProxyBox.Text.Trim();
        Result.Theme = ThemeBox.SelectedIndex >= 0 && ThemeBox.SelectedIndex < ThemeManager.Themes.Length
            ? ThemeManager.Themes[ThemeBox.SelectedIndex].Id
            : ThemeManager.Light;
        Result.Language = LanguageBox.SelectedIndex >= 0 && LanguageBox.SelectedIndex < L10n.Languages.Length
            ? L10n.Languages[LanguageBox.SelectedIndex].Id
            : L10n.Zh;
        Result.ShutdownWhenDone = ShutdownBox.IsChecked == true;
        Result.WarnBundledSoftware = BundledWarnBox.IsChecked == true;
        Result.UpdateCheckEnabled = UpdateCheckBox.IsChecked == true;
        Result.Normalize();

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        CheckNowButton.IsEnabled = false;
        CheckNowButton.Content = L10n.T("upd_checking");
        try
        {
            if (System.Windows.Application.Current is App app)
            {
                await app.CheckForUpdatesAsync(true, this);
            }
        }
        finally
        {
            CheckNowButton.IsEnabled = true;
            CheckNowButton.Content = L10n.T("set_check_now");
        }
    }

    private void ShowWarning(string message) =>
        System.Windows.MessageBox.Show(this, message, L10n.T("set_title"), MessageBoxButton.OK, MessageBoxImage.Warning);
}
