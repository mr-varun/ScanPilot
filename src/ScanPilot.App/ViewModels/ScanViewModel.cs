using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ScanPilot.App.Services;
using Microsoft.UI.Xaml.Media.Imaging;
using ScanPilot.Core.Editing;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;
using ScanPilot.Core.Settings;
using ScanPilot.Imaging;

namespace ScanPilot.App.ViewModels;

public sealed partial class ScanViewModel : ObservableObject
{
    private readonly IScannerService _scanners;
    private readonly ISettingsService _settings;
    private readonly IPresetService _presets;
    private readonly ILogger<ScanViewModel> _logger;
    private bool _initialized;
    private CancellationTokenSource? _capabilitiesCts;

    public ScanViewModel(
        IScannerService scanners,
        DocumentWorkspace workspace,
        ISettingsService settings,
        IPresetService presets,
        ILogger<ScanViewModel> logger)
    {
        _scanners = scanners;
        Workspace = workspace;
        _settings = settings;
        _presets = presets;
        _logger = logger;
        ReloadPresets();
        presets.Changed += (_, _) => ReloadPresets();

        SelectedPageSize = PageSize.A4;
        SelectedAreaShape = CropAspect.Free;
        StatusText = "";
        workspace.Pages.CollectionChanged += (_, _) =>
        {
            ClearPagesCommand.NotifyCanExecuteChanged();
            RemoveBlankPagesCommand.NotifyCanExecuteChanged();
        };

        var showVirtual = settings.Current.ShowVirtualScanner;
        var manual = settings.Current.ManualNetworkScanners;
        settings.Changed += (_, s) =>
        {
            if (s.ShowVirtualScanner != showVirtual || !s.ManualNetworkScanners.SequenceEqual(manual))
            {
                showVirtual = s.ShowVirtualScanner;
                manual = s.ManualNetworkScanners;
                RefreshScannersCommand.Execute(null);
            }
        };
    }

    public DocumentWorkspace Workspace { get; }

    public ObservableCollection<ScannerInfo> Scanners { get; } = [];

    public ObservableCollection<ScanPreset> Presets { get; } = [];

    /// <summary>Saves the current scan options (and the last Save choices) as a one-click preset.</summary>
    public ScanPreset SaveCurrentAsPreset(string name)
    {
        var preset = _presets.Add(name, BuildSettings(), _settings.Current.LastSave);
        SelectedPreset = Presets.FirstOrDefault(p => p.Id == preset.Id) ?? SelectedPreset;
        StatusText = $"Preset \"{preset.Name}\" saved";
        return preset;
    }

    private void ReloadPresets()
    {
        var selectedId = SelectedPreset?.Id;
        Presets.Clear();
        foreach (var preset in _presets.All)
        {
            Presets.Add(preset);
        }

        if (selectedId is not null)
        {
            SelectedPreset = Presets.FirstOrDefault(p => p.Id == selectedId) ?? Presets.FirstOrDefault();
        }
    }

    public ObservableCollection<Choice> DpiChoices { get; } = [];

    public ObservableCollection<Choice> ColorChoices { get; } = [];

    public ObservableCollection<Choice> SourceChoices { get; } = [];

    public IReadOnlyList<PageSize> PageSizes { get; } = PageSize.All;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(PreviewCommand))]
    [NotifyPropertyChangedFor(nameof(IsTwainScanner))]
    public partial ScannerInfo? SelectedScanner { get; set; }

    public bool IsTwainScanner => SelectedScanner?.Kind == ScannerKind.Twain;

    /// <summary>TWAIN only: show the scanner maker's own window instead of ScanPilot's settings.</summary>
    [ObservableProperty]
    public partial bool UseDriverDialog { get; set; }

    [ObservableProperty]
    public partial ScanPreset? SelectedPreset { get; set; }

    [ObservableProperty]
    public partial Choice? SelectedDpi { get; set; }

    [ObservableProperty]
    public partial Choice? SelectedColor { get; set; }

    [ObservableProperty]
    public partial Choice? SelectedSource { get; set; }

    [ObservableProperty]
    public partial PageSize SelectedPageSize { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    public bool HasError
    {
        get => ErrorMessage is not null;
        set
        {
            if (!value)
            {
                ErrorMessage = null; // InfoBar closed by the user
            }
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand))]
    public partial bool IsBusy { get; set; }

    // ───────────── Preview + boxes ─────────────
    private ScannedPage? _preview;
    private ScanSettings? _previewSettings;

    /// <summary>Raised by Auto-detect with the boxes found on the preview.</summary>
    public event EventHandler<IReadOnlyList<CropRect>>? AreasDetected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview), nameof(CanShowPreview))]
    [NotifyCanExecuteChangedFor(nameof(AutoDetectCommand), nameof(ShowPreviewCommand))]
    public partial BitmapImage? PreviewImage { get; private set; }

    public bool HasPreview => PreviewImage is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScanButtonText), nameof(CanShowPreview), nameof(IsPagesVisible))]
    public partial bool IsPreviewVisible { get; set; }

    public bool IsPagesVisible => !IsPreviewVisible;

    /// <summary>"Back to preview" is offered when a preview exists but the pages are shown.</summary>
    public bool CanShowPreview => HasPreview && !IsPreviewVisible;

    public IReadOnlyList<CropAspect> AreaShapes { get; } = CropAspect.All;

    [ObservableProperty]
    public partial CropAspect SelectedAreaShape { get; set; }

    public IReadOnlyList<ScanArea> Areas { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScanButtonText))]
    public partial int AreaCount { get; private set; }

    private bool UsesAreas => IsPreviewVisible && AreaCount > 0 && _preview is not null;

    public string ScanButtonText => UsesAreas ? (AreaCount == 1 ? "Scan 1 area" : $"Scan {AreaCount} areas") : "Scan";

    public async Task EnsureInitializedAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        SelectedPreset = Presets.FirstOrDefault(p => p.Id == _settings.Current.DefaultPresetId) ?? Presets[0];
        await RefreshScannersAsync();
    }

    [RelayCommand]
    private async Task RefreshScannersAsync()
    {
        IsBusy = true;
        StatusText = "Looking for scanners…";
        try
        {
            var found = await _scanners.DiscoverAsync();
            var showVirtual = _settings.Current.ShowVirtualScanner;

            Scanners.Clear();
            foreach (var scanner in found.Where(s => showVirtual || s.Kind != ScannerKind.Virtual))
            {
                Scanners.Add(scanner);
            }

            SelectedScanner = Scanners.FirstOrDefault(s => s.Id == _settings.Current.LastScannerId) ?? Scanners.FirstOrDefault();
            StatusText = Scanners.Count switch
            {
                0 => "No scanner found. Make sure it is switched on and connected, then press Refresh.",
                1 => "1 scanner ready",
                _ => $"{Scanners.Count} scanners ready",
            };
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSelectedScannerChanged(ScannerInfo? value)
    {
        RebuildChoices(value?.Capabilities);
        if (value is null)
        {
            return;
        }

        if (value.Id != _settings.Current.LastScannerId)
        {
            _settings.Update(s => s with { LastScannerId = value.Id });
        }

        _ = LoadCapabilitiesAsync(value);
    }

    private async Task LoadCapabilitiesAsync(ScannerInfo scanner)
    {
        _capabilitiesCts?.Cancel();
        var cts = _capabilitiesCts = new CancellationTokenSource();
        try
        {
            var caps = await _scanners.GetCapabilitiesAsync(scanner, cts.Token);
            if (!cts.IsCancellationRequested && SelectedScanner == scanner && caps != scanner.Capabilities)
            {
                RebuildChoices(caps);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Capability probe failed for {Scanner}", scanner.Name);
        }
    }

    partial void OnSelectedPresetChanged(ScanPreset? value)
    {
        if (value is not null)
        {
            ApplySettings(value.Scan);
        }
    }

    private bool CanScan() => SelectedScanner is not null;

    [RelayCommand(CanExecute = nameof(CanScan), IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        var count = 0;
        await RunDeviceJobAsync(
            async () =>
            {
                if (UsesAreas)
                {
                    count = await ScanAreasAsync(cancellationToken);
                    return;
                }

                StatusText = "Scanning…";
                Workspace.LastPreset = SelectedPreset;
                await foreach (var page in _scanners.ScanAsync(SelectedScanner!, BuildSettings(), Workspace.Session, cancellationToken))
                {
                    count++;
                    Workspace.Add(page);
                    StatusText = $"Scanning… {count} page(s) so far";
                }

                StatusText = count == 0 ? "No pages were scanned. Is there paper in the feeder?" : $"Done: {count} page(s) scanned";
            },
            onCancel: () => StatusText = count == 0 ? "Scan cancelled" : $"Scan stopped after {count} page(s)");
    }

    /// <summary>One full scan at the chosen quality, then every box on the preview becomes its own page.</summary>
    private async Task<int> ScanAreasAsync(CancellationToken cancellationToken)
    {
        Workspace.LastPreset = SelectedPreset;
        var areas = Areas.ToList();
        StatusText = $"Scanning {areas.Count} area(s) in one pass…";

        // Same glass area as the preview, so the boxes line up. The driver window would let the area change.
        var settings = BuildSettings() with { Source = PaperSource.Flatbed, PageSize = _previewSettings!.PageSize, UseDriverDialog = false };
        var count = 0;
        await foreach (var full in _scanners.ScanAsync(SelectedScanner!, settings, Workspace.Session, cancellationToken))
        {
            var pages = await Task.Run(() => AreaExtractor.Extract(full, areas, () => Workspace.Session.NewPagePath(".png")), cancellationToken);
            foreach (var page in pages)
            {
                Workspace.Add(page);
            }

            count += pages.Count;
            TryDelete(full.FilePath);
        }

        IsPreviewVisible = false; // show the results
        StatusText = count == 0 ? "Nothing was scanned." : $"Done: {count} page(s) cut from one scan";
        return count;
    }

    private bool CanPreview() =>
        SelectedScanner is not null && SourceChoices.Any(c => (PaperSource)c.Value == PaperSource.Flatbed);

    /// <summary>Quick low-resolution scan of the whole glass to draw boxes on.</summary>
    [RelayCommand(CanExecute = nameof(CanPreview))]
    private async Task PreviewAsync(CancellationToken cancellationToken)
    {
        await RunDeviceJobAsync(
            async () =>
            {
                StatusText = "Making a quick preview…";
                var dpis = DpiChoices.Select(c => (int)c.Value).ToList();
                var dpi = dpis.Where(d => d >= 75).DefaultIfEmpty(dpis.DefaultIfEmpty(100).Min()).Min();
                var color = ColorChoices.Any(c => (ColorMode)c.Value == ColorMode.Color) ? ColorMode.Color : BuildSettings().ColorMode;
                var settings = BuildSettings() with { Dpi = dpi, ColorMode = color, Source = PaperSource.Flatbed, UseDriverDialog = false };

                ScannedPage? page = null;
                await foreach (var p in _scanners.ScanAsync(SelectedScanner!, settings, Workspace.Session, cancellationToken))
                {
                    page = p;
                }

                if (page is null)
                {
                    StatusText = "The preview came back empty. Try again.";
                    return;
                }

                if (_preview is not null)
                {
                    TryDelete(_preview.FilePath);
                }

                _preview = page;
                _previewSettings = settings;
                PreviewImage = PageItem.CreateImage(page.FilePath, Math.Min(1400, page.WidthPixels));
                IsPreviewVisible = true;
                StatusText = "Draw a box around each item (or press Auto-detect), then press Scan.";
            },
            onCancel: () => StatusText = "Preview cancelled");
    }

    [RelayCommand(CanExecute = nameof(HasPreview))]
    private async Task AutoDetectAsync()
    {
        if (_preview is null)
        {
            return;
        }

        var path = _preview.FilePath;
        var found = await Task.Run(() => AreaDetector.Detect(path));
        AreasDetected?.Invoke(this, found);
        StatusText = found.Count switch
        {
            0 => "Nothing found on the glass. Draw the boxes yourself.",
            1 => "Found 1 item. Adjust the box if needed, then press Scan.",
            _ => $"Found {found.Count} items. Adjust the boxes if needed, then press Scan.",
        };
    }

    [RelayCommand]
    private void ClosePreview() => IsPreviewVisible = false;

    [RelayCommand(CanExecute = nameof(HasPreview))]
    private void ShowPreview() => IsPreviewVisible = true;

    /// <summary>Called by the preview control whenever boxes change.</summary>
    public void UpdateAreas(IReadOnlyList<ScanArea> areas)
    {
        Areas = areas;
        AreaCount = areas.Count;
    }

    /// <summary>Shared busy/error handling for anything that talks to the scanner.</summary>
    private async Task RunDeviceJobAsync(Func<Task> job, Action onCancel)
    {
        ErrorMessage = null;
        IsBusy = true;
        try
        {
            await job();
        }
        catch (OperationCanceledException)
        {
            onCancel();
        }
        catch (ScannerException ex)
        {
            ErrorMessage = ex.Message;
            StatusText = "Scan failed";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected scan failure");
            ErrorMessage = "Something went wrong while scanning. Details were saved to the log file (Settings → Open logs).";
            StatusText = "Scan failed";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private bool HasPages() => Workspace.HasPages;

    [RelayCommand(CanExecute = nameof(HasPages))]
    private void ClearPages()
    {
        Workspace.Clear();
        StatusText = "Pages cleared";
    }

    /// <summary>Adds existing files (PDF pages, photos, TIFF frames) as pages; used by Import and Phone.</summary>
    public async Task ImportFilesAsync(IReadOnlyList<string> paths)
    {
        var importer = App.GetService<ScanPilot.Import.FileImporter>();
        var added = 0;
        IsBusy = true;
        try
        {
            foreach (var path in paths)
            {
                StatusText = $"Importing {Path.GetFileName(path)}…";
                foreach (var page in await importer.ImportAsync(path, Workspace.Session))
                {
                    Workspace.Add(page);
                    added++;
                }
            }

            IsPreviewVisible = false;
            StatusText = added == 1 ? "Imported 1 page" : $"Imported {added} pages";
        }
        catch (ScannerException ex)
        {
            ErrorMessage = ex.Message;
            StatusText = added > 0 ? $"Imported {added} pages, then stopped" : "Import failed";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import failed");
            ErrorMessage = "Could not import the file. Details were saved to the log file.";
            StatusText = "Import failed";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Drops pages with nothing on them (backs of one-sided sheets in a duplex batch).</summary>
    [RelayCommand(CanExecute = nameof(HasPages))]
    private async Task RemoveBlankPagesAsync()
    {
        IsBusy = true;
        try
        {
            var pages = Workspace.Pages.ToList();
            var blank = await Task.Run(() => pages
                .Where(p =>
                {
                    using var bitmap = ImageOps.Load(p.Page.FilePath);
                    return PageAnalysis.IsBlank(bitmap);
                })
                .ToList());
            foreach (var page in blank)
            {
                Workspace.Remove(page);
            }

            StatusText = blank.Count switch
            {
                0 => "No blank pages found",
                1 => "Removed 1 blank page",
                _ => $"Removed {blank.Count} blank pages",
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Blank page check failed");
            ErrorMessage = "Could not check for blank pages. Details were saved to the log file.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenSessionFolder() =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Workspace.Session.Folder}\"") { UseShellExecute = true });

    private ScanSettings BuildSettings() => new()
    {
        Dpi = SelectedDpi?.Value as int? ?? 300,
        ColorMode = SelectedColor?.Value as ColorMode? ?? ColorMode.Grayscale,
        Source = SelectedSource?.Value as PaperSource? ?? PaperSource.Flatbed,
        PageSize = SelectedPageSize,
        UseDriverDialog = IsTwainScanner && UseDriverDialog,
    };

    private void RebuildChoices(ScannerCapabilities? caps)
    {
        var current = SelectedPreset?.Scan is { } presetScan && SelectedDpi is null ? presetScan : BuildSettings();

        DpiChoices.Clear();
        foreach (var dpi in caps?.Resolutions ?? [])
        {
            DpiChoices.Add(new Choice(dpi, $"{dpi} dpi"));
        }

        ColorChoices.Clear();
        foreach (var mode in caps?.ColorModes ?? [])
        {
            ColorChoices.Add(new Choice(mode, Label(mode)));
        }

        SourceChoices.Clear();
        foreach (var source in caps?.Sources ?? [])
        {
            SourceChoices.Add(new Choice(source, Label(source)));
        }

        ApplySettings(current);
        PreviewCommand.NotifyCanExecuteChanged();
    }

    private void ApplySettings(ScanSettings s)
    {
        // Pick the exact value if the scanner supports it, otherwise the closest one.
        SelectedDpi = DpiChoices.FirstOrDefault(c => (int)c.Value == s.Dpi)
            ?? DpiChoices.OrderBy(c => Math.Abs((int)c.Value - s.Dpi)).FirstOrDefault();
        SelectedColor = ColorChoices.FirstOrDefault(c => (ColorMode)c.Value == s.ColorMode) ?? ColorChoices.FirstOrDefault();
        SelectedSource = SourceChoices.FirstOrDefault(c => (PaperSource)c.Value == s.Source) ?? SourceChoices.FirstOrDefault();
        SelectedPageSize = PageSizes.FirstOrDefault(p => p.Name == s.PageSize.Name) ?? PageSize.A4;
    }

    private static string Label(ColorMode mode) => mode switch
    {
        ColorMode.Color => "Color",
        ColorMode.Grayscale => "Grayscale",
        ColorMode.BlackWhite => "Black & white",
        _ => mode.ToString(),
    };

    private static string Label(PaperSource source) => source switch
    {
        PaperSource.Flatbed => "Flatbed (glass)",
        PaperSource.Feeder => "Document feeder",
        PaperSource.FeederDuplex => "Feeder, both sides",
        _ => source.ToString(),
    };
}
