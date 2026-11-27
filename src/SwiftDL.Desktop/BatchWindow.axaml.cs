using Avalonia.Controls;
using Avalonia.Interactivity;
using SwiftDL.Core.Localization;

namespace SwiftDL.Desktop;

public partial class BatchWindow : Window
{
    public BatchWindow()
    {
        InitializeComponent();
        HeaderText.Text = L10n.T("batch");
        SubText.Text = L10n.T("dl_url");
        CancelButton.Content = L10n.T("cancel");
        OkButton.Content = L10n.T("dl_add");
    }

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        var lines = (LinksBox.Text ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Close(lines);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
