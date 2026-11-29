using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using ScanPilot.App.Services;

namespace ScanPilot.App.ViewModels;

/// <summary>State for an InfoBar that reports the result of Save (with "Show in folder").</summary>
public sealed partial class Notice : ObservableObject
{
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = "";

    [ObservableProperty]
    public partial string Message { get; set; } = "";

    [ObservableProperty]
    public partial InfoBarSeverity Severity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFile))]
    public partial string? FilePath { get; set; }

    public bool HasFile => FilePath is not null;

    public void Show(SaveOutcome outcome)
    {
        Severity = outcome.Severity;
        Title = outcome.Title;
        Message = outcome.Message;
        FilePath = outcome.FirstFile;
        IsOpen = true;
    }

    public void ShowError(string message)
    {
        Severity = InfoBarSeverity.Error;
        Title = "Problem";
        Message = message;
        FilePath = null;
        IsOpen = true;
    }

    [RelayCommand]
    private void ShowInFolder()
    {
        if (FilePath is not null && File.Exists(FilePath))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{FilePath}\"") { UseShellExecute = true });
        }
    }
}
