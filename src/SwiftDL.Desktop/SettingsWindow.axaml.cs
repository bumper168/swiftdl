using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using SwiftDL.Core;
using SwiftDL.Core.Localization;
using SwiftDL.Core.Models;
using SwiftDL.Core.Net;
using SwiftDL.Core.Updates;

namespace SwiftDL.Desktop;

public partial class SettingsWindow : Window
{
    private readonly DownloadManager _manager;
    private readonly AppSettings _settings;

    public SettingsWindow(DownloadManager manager)
    {
        _manager = manager;
        _settings = manager.Settings;
        InitializeComponent();

        HeaderText.Text = L10n.T("set_title");
        SaveDirLabel.Text = L10n.T("set_savedir");
        BrowseButton.Content = L10n.T("browse");
        MaxTasksLabel.Text = L10n.T("set_concurrent");
        ConnectionsLabel.Text = L10n.T("set_connections");
        SpeedLabel.Text = L10n.T("set_downlimit");
        LanguageLabel.Text = L10n.T("set_language");
        ThemeLabel.Text = L10n.T("set_theme");
        UpdateCheckBox.Content = L10n.T("set_update_enabled");
        CheckUpdateButton.Content = L10n.T("set_check_now");
        UpdateHint.Text = L10n.T("set_update_hint");
        SaveButton.Content = L10n.T("save");
        CancelButton.Content = L10n.T("cancel");
        VersionHint.Text = $"SwiftDL {App.CurrentVersion}";

        SaveDirBox.Text = _settings.SaveDirectory;
        MaxTasksBox.Text = _settings.MaxConcurrentTasks.ToString();
        ConnectionsBox.Text = _settings.ConnectionsPerTask.ToString();
        SpeedBox.Text = _settings.SpeedLimitKBps.ToString();
        UpdateCheckBox.IsChecked = _settings.UpdateCheckEnabled;

        LanguageCombo.ItemsSource = L10n.Languages.Select(language => language.Name).ToList();
        LanguageCombo.SelectedIndex = Math.Max(0, Array.FindIndex(L10n.Languages, l => l.Id == L10n.Normalize(_settings.Language)));
        ThemeCombo.SelectedIndex = _settings.Theme == "Dark" ? 1 : 0;
    }

    private async void Browse_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = L10n.T("set_savedir"),
            AllowMultiple = false
        });

        if (folders.Count > 0)
        {
            SaveDirBox.Text = folders[0].Path.LocalPath;
        }
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (!int.TryParse(MaxTasksBox.Text, out var maxTasks) || maxTasks < 1)
        {
            UpdateHint.Text = L10n.T("set_warn_concurrent");
            return;
        }

        if (!int.TryParse(ConnectionsBox.Text, out var connections) || connections < 1)
        {
            UpdateHint.Text = L10n.T("set_warn_connections");
            return;
        }

        if (!int.TryParse(SpeedBox.Text, out var speed) || speed < 0)
        {
            UpdateHint.Text = L10n.T("set_warn_down");
            return;
        }

        var directory = (SaveDirBox.Text ?? string.Empty).Trim();
        if (directory.Length == 0)
        {
            UpdateHint.Text = L10n.T("set_warn_dir");
            return;
        }

        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex)
        {
            UpdateHint.Text = L10n.T("set_warn_bad_dir", ex.Message);
            return;
        }

        _settings.SaveDirectory = directory;
        _settings.MaxConcurrentTasks = maxTasks;
        _settings.ConnectionsPerTask = connections;
        _settings.SpeedLimitKBps = speed;
        _settings.Language = L10n.Languages[Math.Max(0, LanguageCombo.SelectedIndex)].Id;
        _settings.Theme = ThemeCombo.SelectedIndex == 1 ? "Dark" : "Light";
        _settings.UpdateCheckEnabled = UpdateCheckBox.IsChecked == true;
        _settings.Save();

        L10n.Set(_settings.Language);
        if (Application.Current is not null)
        {
            Application.Current.RequestedThemeVariant = _settings.Theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        }

        _manager.ApplySettings(_settings);
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private async void CheckUpdate_Click(object? sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        UpdateHint.Text = L10n.T("upd_checking");

        try
        {
            using var http = HttpClientFactory.Create(_settings.ProxyUrl, TimeSpan.FromSeconds(20));
            var checker = new UpdateChecker(http, App.CurrentVersion);
            var release = await checker.CheckAsync(App.CurrentVersion);

            if (release is null)
            {
                UpdateHint.Text = L10n.T("upd_latest", App.CurrentVersion);
            }
            else
            {
                UpdateHint.Text = L10n.T("upd_current", App.CurrentVersion, release.Version);
                var platformAsset = release.Assets.FirstOrDefault(asset =>
                    asset.Name.Contains(OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsLinux() ? "linux" : "win", StringComparison.OrdinalIgnoreCase));
                if (platformAsset is not null)
                {
                    MainWindow.RevealInShell(release.PageUrl);
                }
            }
        }
        catch (Exception ex)
        {
            UpdateHint.Text = L10n.T("upd_failed", ex.Message);
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
        }
    }
}
