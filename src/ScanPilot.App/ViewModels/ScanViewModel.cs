using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;
using ScanPilot.Core.Settings;

namespace ScanPilot.App.ViewModels;

public sealed partial class ScanViewModel : ObservableObject
{
    private readonly IScannerService _scanners;
    private readonly IScanSessionStore _sessions;
    private readonly ISettingsService _settings;
    private readonly ILogger<ScanViewModel> _logger;
    private ScanSession? _session;
    private bool _initialized;
    private bool _applyingPreset;

    public ScanViewModel(
        IScannerService scanners,
        IScanSessionStore sessions,
        ISettingsService settings,
        ILogger<ScanViewModel> logger)
    {
        _scanners = scanners;
        _sessions = sessions;
        _settings = settings;
        _logger = logger;

        SelectedPageSize = PageSize.A4;
        StatusText = "";
        Pages.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasPages));
            OnPropertyChanged(nameof(PageCountText));
            ClearPagesCommand.NotifyCanExecuteChanged();
        };

        var showVirtual = settings.Current.ShowVirtualScanner;
        settings.Changed += (_, s) =>
        {
            if (s.ShowVirtualScanner != showVirtual)
            {
                showVirtual = s.ShowVirtualScanner;
                RefreshScannersCommand.Execute(null);
            }
        };
    }

    public ObservableCollection<ScannerInfo> Scanners { get; } = [];

    public IReadOnlyList<ScanPreset> Presets { get; } = BuiltInPresets.All;

    public ObservableCollection<Choice> DpiChoices { get; } = [];

    public ObservableCollection<Choice> ColorChoices { get; } = [];

    public ObservableCollection<Choice> SourceChoices { get; } = [];

    public IReadOnlyList<PageSize> PageSizes { get; } = PageSize.All;

    public ObservableCollection<PageItem> Pages { get; } = [];

    public bool HasPages => Pages.Count > 0;

    public string PageCountText => Pages.Count == 1 ? "1 page" : $"{Pages.Count} pages";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    public partial ScannerInfo? SelectedScanner { get; set; }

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
    public partial bool IsBusy { get; set; }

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
        if (value is not null && value.Id != _settings.Current.LastScannerId)
        {
            _settings.Update(s => s with { LastScannerId = value.Id });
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
        ErrorMessage = null;
        IsBusy = true;
        _session ??= _sessions.CreateSession();
        var count = 0;
        try
        {
            StatusText = "Scanning…";
            await foreach (var page in _scanners.ScanAsync(SelectedScanner!, BuildSettings(), _session, cancellationToken))
            {
                count++;
                Pages.Add(PageItem.Create(page, Pages.Count + 1));
                StatusText = $"Scanning… {count} page(s) so far";
            }

            StatusText = count == 0 ? "No pages were scanned. Is there paper in the feeder?" : $"Done: {count} page(s) scanned";
        }
        catch (OperationCanceledException)
        {
            StatusText = count == 0 ? "Scan cancelled" : $"Scan stopped after {count} page(s)";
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

    [RelayCommand(CanExecute = nameof(HasPages))]
    private void ClearPages()
    {
        Pages.Clear();
        if (_session is not null)
        {
            _sessions.DeleteSession(_session);
            _session = null;
        }

        StatusText = "Pages cleared";
    }

    [RelayCommand]
    private void OpenSessionFolder()
    {
        if (_session is not null)
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_session.Folder}\"") { UseShellExecute = true });
        }
    }

    private ScanSettings BuildSettings() => new()
    {
        Dpi = SelectedDpi?.Value as int? ?? 300,
        ColorMode = SelectedColor?.Value as ColorMode? ?? ColorMode.Grayscale,
        Source = SelectedSource?.Value as PaperSource? ?? PaperSource.Flatbed,
        PageSize = SelectedPageSize,
    };

    private void RebuildChoices(ScannerCapabilities? caps)
    {
        var current = BuildSettings();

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
    }

    private void ApplySettings(ScanSettings s)
    {
        if (_applyingPreset)
        {
            return;
        }

        _applyingPreset = true;
        try
        {
            // Pick the exact value if the scanner supports it, otherwise the closest one.
            SelectedDpi = DpiChoices.FirstOrDefault(c => (int)c.Value == s.Dpi)
                ?? DpiChoices.OrderBy(c => Math.Abs((int)c.Value - s.Dpi)).FirstOrDefault();
            SelectedColor = ColorChoices.FirstOrDefault(c => (ColorMode)c.Value == s.ColorMode) ?? ColorChoices.FirstOrDefault();
            SelectedSource = SourceChoices.FirstOrDefault(c => (PaperSource)c.Value == s.Source) ?? SourceChoices.FirstOrDefault();
            SelectedPageSize = PageSizes.FirstOrDefault(p => p.Name == s.PageSize.Name) ?? PageSize.A4;
        }
        finally
        {
            _applyingPreset = false;
        }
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
