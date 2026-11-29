using Microsoft.UI.Xaml.Controls;
using ScanPilot.App.ViewModels;

namespace ScanPilot.App.Views;

public sealed partial class PrintSheetDialog : ContentDialog
{
    public PrintSheetDialog(PrintSheetViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public PrintSheetViewModel ViewModel { get; }
}
