using Microsoft.UI.Xaml.Controls;
using ScanPilot.App.ViewModels;

namespace ScanPilot.App.Views;

public sealed partial class SaveDialog : ContentDialog
{
    public SaveDialog(SaveViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SaveViewModel ViewModel { get; }
}
