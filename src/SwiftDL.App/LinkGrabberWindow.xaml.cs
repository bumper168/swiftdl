using System.Windows;
using SwiftDL.Core;

namespace SwiftDL.App;

public partial class LinkGrabberWindow : Window
{
    private readonly DownloadManager _manager;

    public LinkGrabberWindow(DownloadManager manager)
    {
        InitializeComponent();
        _manager = manager;
        ApplyLanguage();
        Loaded += (_, _) => InputBox.Focus();
    }

    private void ApplyLanguage()
    {
        Title = L10n.T("lg_title");
        L10n.ApplyFlow(this);
        TitleText.Text = L10n.T("lg_title");
        HintText.Text = L10n.T("lg_hint");
        AutoStartBox.Content = L10n.T("lg_autostart");
        AddButton.Content = L10n.T("lg_add");
        CancelButton.Content = L10n.T("cancel");
        TipText.Text = L10n.T("lg_tip");
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var lines = InputBox.Text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var added = 0;
        var duplicate = 0;
        var invalid = 0;
        var failed = 0;
        var lastError = string.Empty;

        var autoStart = AutoStartBox.IsChecked == true;

        foreach (var line in lines)
        {
            if (!seen.Add(line))
            {
                duplicate++;
                continue;
            }

            if (!IsLink(line))
            {
                invalid++;
                continue;
            }

            try
            {
                var task = _manager.Enqueue(line);
                if (!autoStart)
                {
                    _manager.Pause(task.Id);
                }

                added++;
            }
            catch (Exception ex)
            {
                failed++;
                lastError = ex.Message;
            }
        }

        var parts = new List<string> { L10n.T("lg_result", added) };
        if (duplicate > 0)
        {
            parts.Add(L10n.T("lg_dup", duplicate));
        }

        if (invalid > 0)
        {
            parts.Add(L10n.T("lg_invalid", invalid));
        }

        if (failed > 0)
        {
            parts.Add(L10n.T("lg_failed", failed, lastError));
        }

        ResultText.Text = string.Join(" · ", parts);

        if (added > 0)
        {
            InputBox.Clear();
        }
    }

    private static bool IsLink(string text)
    {
        if (text.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
