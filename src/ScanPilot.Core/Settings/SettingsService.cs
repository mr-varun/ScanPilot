using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace ScanPilot.Core.Settings;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

public sealed record AppSettings
{
    public AppTheme Theme { get; init; } = AppTheme.System;
    public string OutputFolder { get; init; } = AppPaths.DefaultOutputFolder;
    public string DefaultPresetId { get; init; } = "document";
    public string? LastScannerId { get; init; }

    /// <summary>Show the built-in virtual test scanner in the device list.</summary>
    public bool ShowVirtualScanner { get; init; } = true;

    /// <summary>Last choices in the Save dialog, so repeated jobs (e.g. passport photos) are one click.</summary>
    public SaveOptions LastSave { get; init; } = new();

    /// <summary>The user's own one-click presets.</summary>
    public IReadOnlyList<Presets.ScanPreset> CustomPresets { get; init; } = [];

    /// <summary>Network scanners added by IP address (when automatic discovery cannot see them).</summary>
    public IReadOnlyList<string> ManualNetworkScanners { get; init; } = [];

    public bool Equals(AppSettings? other) =>
        other is not null
        && Theme == other.Theme
        && OutputFolder == other.OutputFolder
        && DefaultPresetId == other.DefaultPresetId
        && LastScannerId == other.LastScannerId
        && ShowVirtualScanner == other.ShowVirtualScanner
        && LastSave == other.LastSave
        && CustomPresets.SequenceEqual(other.CustomPresets)
        && ManualNetworkScanners.SequenceEqual(other.ManualNetworkScanners);

    public override int GetHashCode() => HashCode.Combine(Theme, OutputFolder, DefaultPresetId, LastScannerId, ShowVirtualScanner, LastSave, CustomPresets.Count, ManualNetworkScanners.Count);
}

public sealed record SaveOptions
{
    public Presets.OutputFormat Format { get; init; } = Presets.OutputFormat.Pdf;
    public Presets.SizeMode SizeMode { get; init; } = Presets.SizeMode.Balanced;
    public int TargetKb { get; init; } = 200;
    public bool UseExactPixelSize { get; init; }
    public int ExactWidth { get; init; } = 200;
    public int ExactHeight { get; init; } = 230;
    public string FileNameTemplate { get; init; } = "Scan_{date}_{counter}";

    /// <summary>PDFs get an invisible OCR text layer (searchable, copyable).</summary>
    public bool Searchable { get; init; } = true;
}

public interface ISettingsService
{
    AppSettings Current { get; }

    event EventHandler<AppSettings>? Changed;

    void Update(Func<AppSettings, AppSettings> change);
}

/// <summary>Persists <see cref="AppSettings"/> as JSON. Corrupt files fall back to defaults.</summary>
public sealed class JsonSettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _file;
    private readonly ILogger<JsonSettingsService> _logger;
    private readonly Lock _gate = new();

    public JsonSettingsService(AppPaths paths, ILogger<JsonSettingsService> logger)
    {
        _file = paths.SettingsFile;
        _logger = logger;
        Current = Load();
    }

    public AppSettings Current { get; private set; }

    public event EventHandler<AppSettings>? Changed;

    public void Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings updated;
        lock (_gate)
        {
            updated = change(Current);
            if (updated == Current)
            {
                return;
            }

            Current = updated;
            Save(updated);
        }

        Changed?.Invoke(this, updated);
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_file), JsonOptions) ?? new AppSettings();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Settings file {File} could not be read; using defaults", _file);
        }

        return new AppSettings();
    }

    private void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(tmp, _file, overwrite: true); // atomic replace: no half-written settings on crash
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Could not save settings to {File}", _file);
        }
    }
}
