using Microsoft.UI.Xaml.Controls;
using ScanPilot.App.ViewModels;

namespace ScanPilot.App.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; } = App.GetService<SettingsViewModel>();

    private void RemoveNetworkScanner_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if ((sender as Microsoft.UI.Xaml.FrameworkElement)?.Tag is string address)
        {
            ViewModel.RemoveNetworkScannerCommand.Execute(address);
        }
    }
}
