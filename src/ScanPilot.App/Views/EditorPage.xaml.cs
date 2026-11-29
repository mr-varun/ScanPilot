using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ScanPilot.App.Services;
using ScanPilot.App.ViewModels;

namespace ScanPilot.App.Views;

public sealed partial class EditorPage : Page
{
    public EditorPage()
    {
        InitializeComponent();

        // The crop control is driven from here (it works in display pixels, the VM in image pixels).
        Canvas.Source = ViewModel.Preview;
        Canvas.CropChanged += (_, crop) => ViewModel.Crop = crop;
        ViewModel.CropShapeRequested += (_, _) => ResetCropShape();
        ViewModel.PropertyChanged += OnViewModelChanged;
    }

    public EditorViewModel ViewModel { get; } = App.GetService<EditorViewModel>();

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(EditorViewModel.Preview):
                Canvas.Source = ViewModel.Preview;
                break;
            case nameof(EditorViewModel.IsCropping):
                Canvas.IsCropEnabled = ViewModel.IsCropping;
                break;
        }
    }

    private void ResetCropShape()
    {
        var page = ViewModel.Workspace.Current?.Page;
        Canvas.IsCropEnabled = true;
        Canvas.SetAspect(ViewModel.SelectedAspect.Ratio, page?.WidthPixels ?? 0, page?.HeightPixels ?? 0);
    }

    private async void PrintSheet_Click(object sender, RoutedEventArgs e) =>
        await SafeUi.RunAsync(
            async () =>
            {
                if (ViewModel.Workspace.Current?.Page is not { } page)
                {
                    return;
                }

                var options = new PrintSheetViewModel(page.WidthPixels, page.HeightPixels);
                var dialog = new PrintSheetDialog(options) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary || options.Capacity == 0)
                {
                    return;
                }

                await ViewModel.CreatePrintSheetAsync(options.BuildLayout(), options.CutLines, options.SelectedPhoto.ShortName);
            },
            ViewModel.Notice.ShowError,
            "make the print sheet");

    private async void Save_Click(object sender, RoutedEventArgs e) =>
        await SafeUi.RunAsync(
            async () =>
            {
                var outcome = await App.GetService<SaveFlow>().RunAsync(XamlRoot, ViewModel.Workspace.Pages.ToList(), ViewModel.Workspace.Current);
                if (outcome is not null)
                {
                    ViewModel.Notice.Show(outcome);
                }
            },
            ViewModel.Notice.ShowError,
            "save");
}
