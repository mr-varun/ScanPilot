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
    }

    public ScanViewModel ViewModel { get; } = App.GetService<ScanViewModel>();

    public Notice Notice { get; } = new();

    private void Edit_Click(object sender, RoutedEventArgs e) => OpenInEditor(PagesGrid.SelectedItem as PageItem);

    private void PagesGrid_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) =>
        OpenInEditor((e.OriginalSource as FrameworkElement)?.DataContext as PageItem ?? PagesGrid.SelectedItem as PageItem);

    private void OpenInEditor(PageItem? page)
    {
        var workspace = ViewModel.Workspace;
        workspace.Current = page ?? workspace.Current ?? workspace.Pages.FirstOrDefault();
        App.Current.MainWindow?.NavigateTo("editor");
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var outcome = await App.GetService<SaveFlow>().RunAsync(XamlRoot, ViewModel.Workspace.Pages.ToList(), currentPage: null);
        if (outcome is not null)
        {
            Notice.Show(outcome);
        }
    }
}
