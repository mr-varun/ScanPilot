using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScanPilot.Core;
using ScanPilot.Core.Settings;
using Windows.Storage.Pickers;

namespace ScanPilot.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly AppPaths _paths;

    public SettingsViewModel(ISettingsService settings, AppPaths paths)
    {
        _settings = settings;
        _paths = paths;

        var current = settings.Current;
        ThemeIndex = (int)current.Theme;
        OutputFolder = current.OutputFolder;
        ShowVirtualScanner = current.ShowVirtualScanner;
    }

    public string Version => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "dev";

    /// <summary>0 = System, 1 = Light, 2 = Dark (matches <see cref="AppTheme"/>).</summary>
    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    [ObservableProperty]
    public partial string OutputFolder { get; set; }

    [ObservableProperty]
    public partial bool ShowVirtualScanner { get; set; }

    partial void OnThemeIndexChanged(int value)
    {
        if (value >= 0)
        {
            _settings.Update(s => s with { Theme = (AppTheme)value });
        }
    }

    partial void OnOutputFolderChanged(string value) => _settings.Update(s => s with { OutputFolder = value });

    partial void OnShowVirtualScannerChanged(bool value) => _settings.Update(s => s with { ShowVirtualScanner = value });

    [RelayCommand]
    private async Task BrowseOutputFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Current.MainWindow!.Handle);

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            OutputFolder = folder.Path;
        }
    }

    [RelayCommand]
    private void OpenLogsFolder() => OpenFolder(_paths.LogsFolder);

    [RelayCommand]
    private void OpenAppDataFolder() => OpenFolder(_paths.RootFolder);

    private static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }
}
