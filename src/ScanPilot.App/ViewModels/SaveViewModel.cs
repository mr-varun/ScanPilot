using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Settings;
using ScanPilot.Export;
using Windows.Storage.Pickers;

namespace ScanPilot.App.ViewModels;

/// <summary>Options shown in the Save dialog. Remembers the last choices.</summary>
public sealed partial class SaveViewModel : ObservableObject
{
    private static readonly OutputFormat[] Formats = [OutputFormat.Pdf, OutputFormat.Jpeg, OutputFormat.Png];
    private static readonly SizeMode[] Modes = [SizeMode.Original, SizeMode.High, SizeMode.Balanced, SizeMode.Small, SizeMode.TargetSize];

    private readonly ISettingsService _settings;

    /// <param name="defaults">Output settings of the preset used for the scan; null = last used choices.</param>
    public SaveViewModel(ISettingsService settings, SaveOptions? defaults = null)
    {
        _settings = settings;
        var last = defaults ?? settings.Current.LastSave;
        FormatIndex = Math.Max(0, Array.IndexOf(Formats, last.Format));
        SizeModeIndex = Math.Max(0, Array.IndexOf(Modes, last.SizeMode));
        TargetKb = last.TargetKb;
        UseExactPixelSize = last.UseExactPixelSize;
        ExactWidth = last.ExactWidth;
        ExactHeight = last.ExactHeight;
        FileNameTemplate = last.FileNameTemplate;
        Searchable = last.Searchable;
        OutputFolder = settings.Current.OutputFolder;
    }

    public IReadOnlyList<string> FormatNames { get; } = ["PDF document", "JPG image", "PNG image (lossless)"];

    public IReadOnlyList<string> SizeModeNames { get; } =
        ["Original (largest, no loss)", "High quality", "Balanced (recommended)", "Small file", "Under a size limit"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTargetSize), nameof(FormatHint), nameof(ShowSearchable))]
    public partial int FormatIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTargetSize))]
    public partial int SizeModeIndex { get; set; }

    [ObservableProperty]
    public partial double TargetKb { get; set; }

    [ObservableProperty]
    public partial bool UseExactPixelSize { get; set; }

    [ObservableProperty]
    public partial double ExactWidth { get; set; }

    [ObservableProperty]
    public partial double ExactHeight { get; set; }

    [ObservableProperty]
    public partial string FileNameTemplate { get; set; }

    [ObservableProperty]
    public partial string OutputFolder { get; set; }

    /// <summary>Set when the dialog is opened from the editor with a page selected.</summary>
    [ObservableProperty]
    public partial bool HasCurrentPage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PagesIndex))]
    public partial bool OnlyCurrentPage { get; set; }

    /// <summary>0 = all pages, 1 = only the current page (for RadioButtons).</summary>
    public int PagesIndex
    {
        get => OnlyCurrentPage ? 1 : 0;
        set => OnlyCurrentPage = value == 1;
    }

    [ObservableProperty]
    public partial int PageCount { get; set; }

    public string AllPagesLabel => PageCount == 1 ? "The page" : $"All {PageCount} pages";

    public bool IsTargetSize => Modes[Math.Clamp(SizeModeIndex, 0, Modes.Length - 1)] == SizeMode.TargetSize;

    public OutputFormat Format => Formats[Math.Clamp(FormatIndex, 0, Formats.Length - 1)];

    /// <summary>Make PDFs searchable with OCR (only offered when Windows has an OCR language).</summary>
    [ObservableProperty]
    public partial bool Searchable { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSearchable))]
    public partial bool CanMakeSearchable { get; set; }

    public bool ShowSearchable => CanMakeSearchable && Format == OutputFormat.Pdf;

    public string FormatHint => Format switch
    {
        OutputFormat.Pdf => "One PDF file with all pages. The size limit applies to the whole file.",
        OutputFormat.Jpeg => "One JPG per page. The size limit applies to each image. Best for photos and online forms.",
        _ => "One PNG per page, no quality loss. Larger files.",
    };

    partial void OnPageCountChanged(int value) => OnPropertyChanged(nameof(AllPagesLabel));

    public FileSizeRule BuildRule()
    {
        var mode = Modes[Math.Clamp(SizeModeIndex, 0, Modes.Length - 1)];
        return new FileSizeRule
        {
            Mode = mode,
            MaxBytes = mode == SizeMode.TargetSize ? (long)(Math.Max(1, ValueOr(TargetKb, 200)) * 1024) : null,
            KeepPixelSize = UseExactPixelSize,
        };
    }

    public PixelSize? BuildPixelSize() =>
        UseExactPixelSize ? new PixelSize(Math.Max(1, (int)ValueOr(ExactWidth, 200)), Math.Max(1, (int)ValueOr(ExactHeight, 230))) : null;

    /// <summary>Saves the choices for next time.</summary>
    public void Remember()
    {
        var options = new SaveOptions
        {
            Format = Format,
            SizeMode = Modes[Math.Clamp(SizeModeIndex, 0, Modes.Length - 1)],
            TargetKb = (int)ValueOr(TargetKb, 200),
            UseExactPixelSize = UseExactPixelSize,
            ExactWidth = (int)ValueOr(ExactWidth, 200),
            ExactHeight = (int)ValueOr(ExactHeight, 230),
            FileNameTemplate = string.IsNullOrWhiteSpace(FileNameTemplate) ? "Scan_{date}_{counter}" : FileNameTemplate.Trim(),
            Searchable = Searchable,
        };
        _settings.Update(s => s with { LastSave = options, OutputFolder = OutputFolder });
    }

    [RelayCommand]
    private void UsePassportPreset()
    {
        FormatIndex = Array.IndexOf(Formats, OutputFormat.Jpeg);
        SizeModeIndex = Array.IndexOf(Modes, SizeMode.TargetSize);
        TargetKb = 50;
        UseExactPixelSize = true;
        ExactWidth = 200;
        ExactHeight = 230;
        FileNameTemplate = "Photo_{date}_{counter}";
    }

    [RelayCommand]
    private void UseSignaturePreset()
    {
        FormatIndex = Array.IndexOf(Formats, OutputFormat.Jpeg);
        SizeModeIndex = Array.IndexOf(Modes, SizeMode.TargetSize);
        TargetKb = 20;
        UseExactPixelSize = true;
        ExactWidth = 140;
        ExactHeight = 60;
        FileNameTemplate = "Signature_{date}_{counter}";
    }

    [RelayCommand]
    private async Task BrowseFolderAsync()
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

    private static double ValueOr(double value, double fallback) => double.IsNaN(value) || value <= 0 ? fallback : value;
}
