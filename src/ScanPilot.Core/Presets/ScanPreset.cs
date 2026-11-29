using ScanPilot.Core.Scanning;

namespace ScanPilot.Core.Presets;

public enum OutputFormat
{
    Pdf,
    Tiff,
    Jpeg,
    Png,
}

/// <summary>Quality / size trade-off used when exporting.</summary>
public enum SizeMode
{
    /// <summary>Keep scanned pixels untouched (lossless).</summary>
    Original,
    High,
    Balanced,
    Small,

    /// <summary>Iteratively compress until the file fits <see cref="FileSizeRule.MaxBytes"/>.</summary>
    TargetSize,
}

/// <summary>How big the exported file is allowed to be.</summary>
public sealed record FileSizeRule
{
    public SizeMode Mode { get; init; } = SizeMode.Balanced;

    /// <summary>Only used when <see cref="Mode"/> is <see cref="SizeMode.TargetSize"/>.</summary>
    public long? MaxBytes { get; init; }

    /// <summary>JPEG quality 1–100 for photo-like pages, derived from <see cref="Mode"/> unless overridden.</summary>
    public int? JpegQualityOverride { get; init; }

    /// <summary>Downscale to this DPI on export (null = keep scan DPI).</summary>
    public int? MaxExportDpi { get; init; }

    /// <summary>
    /// When hitting a target size, only lower JPEG quality and never shrink the image
    /// (needed when a form demands exact pixel dimensions).
    /// </summary>
    public bool KeepPixelSize { get; init; }

    public int JpegQuality => JpegQualityOverride ?? Mode switch
    {
        SizeMode.Original => 100,
        SizeMode.High => 90,
        SizeMode.Balanced => 75,
        SizeMode.Small => 55,
        SizeMode.TargetSize => 75, // starting point; the exporter lowers it as needed
        _ => 75,
    };

    /// <summary>DPI cap applied on export: explicit override, else a sensible default per mode.</summary>
    public int? EffectiveMaxDpi => MaxExportDpi ?? Mode switch
    {
        SizeMode.Small => 150,
        SizeMode.Balanced => 300,
        _ => null,
    };

    /// <summary>Lossless output (PNG inside PDFs, no JPEG artifacts).</summary>
    public bool IsLossless => Mode == SizeMode.Original;

    public string Describe() => Mode switch
    {
        SizeMode.TargetSize when MaxBytes is { } max => $"Max {FormatBytes(max)}",
        SizeMode.Original => "Original quality",
        _ => $"{Mode} quality",
    };

    public static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / (1024d * 1024):0.##} MB",
        >= 1024 => $"{bytes / 1024d:0.#} KB",
        _ => $"{bytes} B",
    };

    public static FileSizeRule Target(long maxBytes) => new() { Mode = SizeMode.TargetSize, MaxBytes = maxBytes };

    public static FileSizeRule Balanced { get; } = new();
}

/// <summary>A one-click scan profile ("Document → PDF", "Photo", ...).</summary>
public sealed record ScanPreset
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = "";

    /// <summary>Segoe Fluent Icons glyph shown on the preset card.</summary>
    public string Glyph { get; init; } = "";

    public ScanSettings Scan { get; init; } = new();
    public OutputFormat Format { get; init; } = OutputFormat.Pdf;
    public FileSizeRule Size { get; init; } = FileSizeRule.Balanced;

    /// <summary>Naming template, e.g. "Scan_{date}_{counter}".</summary>
    public string FileNameTemplate { get; init; } = "Scan_{date}_{counter}";

    /// <summary>Exact output pixel size (online forms), or null to keep the scan size.</summary>
    public int? ExactWidth { get; init; }

    public int? ExactHeight { get; init; }

    /// <summary>The Save dialog defaults this preset brings.</summary>
    public Settings.SaveOptions ToSaveOptions() => new()
    {
        Format = Format,
        SizeMode = Size.Mode,
        TargetKb = Size.MaxBytes is { } max ? (int)Math.Max(1, max / 1024) : 200,
        UseExactPixelSize = ExactWidth is not null && ExactHeight is not null,
        ExactWidth = ExactWidth ?? 200,
        ExactHeight = ExactHeight ?? 230,
        FileNameTemplate = FileNameTemplate,
    };

    public bool IsBuiltIn { get; init; }
}
