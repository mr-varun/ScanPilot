using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ScanPilot.App.Services;
using ScanPilot.App.ViewModels;

namespace ScanPilot.App.Views;

public sealed partial class ScanPage : Page
{
    public ScanPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.EnsureInitializedAsync();

        // The box editor works in display pixels; the view model only needs the finished areas.
        AreaEditor.Source = ViewModel.PreviewImage;
        AreaEditor.NewAreaShape = ViewModel.SelectedAreaShape;
        AreaEditor.AreasChanged += (_, _) => ViewModel.UpdateAreas(AreaEditor.Areas);
        ViewModel.AreasDetected += (_, rects) => AreaEditor.SetAreas(rects, ScanPilot.Core.Editing.CropAspect.Free);
        ViewModel.PropertyChanged += OnViewModelChanged;
    }

    public ScanViewModel ViewModel { get; } = App.GetService<ScanViewModel>();

    public Notice Notice { get; } = new();

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ScanViewModel.PreviewImage):
                AreaEditor.Source = ViewModel.PreviewImage;
                break;
            case nameof(ScanViewModel.SelectedAreaShape):
                AreaEditor.NewAreaShape = ViewModel.SelectedAreaShape;
                AreaEditor.ApplyShapeToSelected(ViewModel.SelectedAreaShape);
                break;
        }
    }

    private void ClearAreas_Click(object sender, RoutedEventArgs e) => AreaEditor.ClearAreas();

    private async void Import_Click(object sender, RoutedEventArgs e) =>
        await SafeUi.RunAsync(
            async () =>
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
                foreach (var ext in ScanPilot.Import.FileImporter.Extensions)
                {
                    picker.FileTypeFilter.Add(ext);
                }

                WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.MainWindow!.Handle);
                var files = await picker.PickMultipleFilesAsync();
                if (files.Count > 0)
                {
                    await ViewModel.ImportFilesAsync(files.Select(f => f.Path).ToList());
                }
            },
            Notice.ShowError,
            "import the files");

    private async void Phone_Click(object sender, RoutedEventArgs e) =>
        await SafeUi.RunAsync(
            () => PhoneDialog.ShowAsync(XamlRoot, path => ViewModel.ImportFilesAsync([path])),
            Notice.ShowError,
            "start phone scanning");

    private async void SaveAsPreset_Click(object sender, RoutedEventArgs e) =>
        await SafeUi.RunAsync(
            async () =>
            {
                var name = await TextPrompt.ShowAsync(
                    XamlRoot,
                    "Save as preset",
                    "Preset name (it also keeps your last Save choices: format, size limit, pixel size)",
                    "My preset",
                    "Save");
                if (name is not null)
                {
                    ViewModel.SaveCurrentAsPreset(name);
                }
            },
            Notice.ShowError,
            "save the preset");

    private void Edit_Click(object sender, RoutedEventArgs e) => OpenInEditor(PagesGrid.SelectedItem as PageItem);

    private void PagesGrid_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) =>
        OpenInEditor((e.OriginalSource as FrameworkElement)?.DataContext as PageItem ?? PagesGrid.SelectedItem as PageItem);

    private void OpenInEditor(PageItem? page)
    {
        var workspace = ViewModel.Workspace;
        workspace.Current = page ?? workspace.Current ?? workspace.Pages.FirstOrDefault();
        App.Current.MainWindow?.NavigateTo("editor");
    }

    private async void Save_Click(object sender, RoutedEventArgs e) =>
        await SafeUi.RunAsync(
            async () =>
            {
                var outcome = await App.GetService<SaveFlow>().RunAsync(XamlRoot, ViewModel.Workspace.Pages.ToList(), currentPage: null);
                if (outcome is not null)
                {
                    Notice.Show(outcome);
                }
            },
            Notice.ShowError,
            "save");
}
