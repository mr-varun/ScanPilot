using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ScanPilot.App.Views;

/// <summary>A small "type a name" dialog.</summary>
public static class TextPrompt
{
    /// <returns>The trimmed text, or null when cancelled or empty.</returns>
    public static async Task<string?> ShowAsync(XamlRoot root, string title, string header, string initial, string okText)
    {
        var box = new TextBox { Header = header, Text = initial, MinWidth = 320 };
        box.Loaded += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = box,
            PrimaryButtonText = okText,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(box.Text)
            ? box.Text.Trim()
            : null;
    }
}
