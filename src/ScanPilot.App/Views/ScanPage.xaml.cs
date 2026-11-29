using Microsoft.UI.Xaml.Controls;
using ScanPilot.App.ViewModels;

namespace ScanPilot.App.Views;

public sealed partial class ScanPage : Page
{
    public ScanPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.EnsureInitializedAsync();
    }

    public ScanViewModel ViewModel { get; } = App.GetService<ScanViewModel>();
}
