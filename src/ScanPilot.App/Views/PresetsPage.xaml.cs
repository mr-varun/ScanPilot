using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ScanPilot.App.ViewModels;
using ScanPilot.Core.Presets;

namespace ScanPilot.App.Views;

public sealed partial class PresetsPage : Page
{
    public PresetsPage()
    {
        InitializeComponent();
    }

    public PresetsViewModel ViewModel { get; } = App.GetService<PresetsViewModel>();

    private async void Rename_Click(object sender, RoutedEventArgs e) =>
        await ScanPilot.App.Services.SafeUi.RunAsync(() => RenameAsync(sender), _ => { }, "rename the preset");

    private async void Delete_Click(object sender, RoutedEventArgs e) =>
        await ScanPilot.App.Services.SafeUi.RunAsync(() => DeleteAsync(sender), _ => { }, "delete the preset");

    private async Task RenameAsync(object sender)
    {
        if ((sender as FrameworkElement)?.Tag is not ScanPreset preset)
        {
            return;
        }

        var name = await TextPrompt.ShowAsync(XamlRoot, "Rename preset", "Name", preset.Name, "Rename");
        if (name is not null)
        {
            ViewModel.Rename(preset, name);
        }
    }

    private async Task DeleteAsync(object sender)
    {
        if ((sender as FrameworkElement)?.Tag is not ScanPreset preset)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Delete \"{preset.Name}\"?",
            Content = "Scans you already saved are not affected.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ActualTheme,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            ViewModel.Delete(preset);
        }
    }
}
