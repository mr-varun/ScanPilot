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
        foreach (var address in current.ManualNetworkScanners)
        {
            NetworkScanners.Add(address);
        }
    }

    public string Version => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "dev";

    /// <summary>Network scanners typed in by IP address (when automatic discovery can't see them).</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> NetworkScanners { get; } = [];

    [ObservableProperty]
    public partial string NewNetworkScanner { get; set; } = "";

    [ObservableProperty]
    public partial string? NetworkScannerError { get; set; }

    [RelayCommand]
    private void AddNetworkScanner()
    {
        var uri = ScanPilot.Drivers.Escl.EsclUri.FromUserInput(NewNetworkScanner);
        if (uri is null)
        {
            NetworkScannerError = "Type the scanner's IP address, for example 192.168.1.25 (find it on the printer's screen or network report).";
            return;
        }

        NetworkScannerError = null;
        var text = NewNetworkScanner.Trim();
        if (!NetworkScanners.Contains(text, StringComparer.OrdinalIgnoreCase))
        {
            NetworkScanners.Add(text);
            SaveNetworkScanners();
        }

        NewNetworkScanner = "";
    }

    [RelayCommand]
    private void RemoveNetworkScanner(string address)
    {
        NetworkScanners.Remove(address);
        SaveNetworkScanners();
    }

    private void SaveNetworkScanners() => _settings.Update(s => s with { ManualNetworkScanners = NetworkScanners.ToList() });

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
