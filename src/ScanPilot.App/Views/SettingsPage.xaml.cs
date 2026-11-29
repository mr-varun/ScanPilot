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
}
