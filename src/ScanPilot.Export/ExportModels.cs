using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;

namespace ScanPilot.Export;

/// <summary>One page to export (already cropped/rotated by the editor).</summary>
public sealed record ExportPage(string SourcePath, int Dpi, ColorMode ColorMode);

public sealed record PixelSize(int Width, int Height);

public sealed record ExportRequest
{
    public required IReadOnlyList<ExportPage> Pages { get; init; }
    public required OutputFormat Format { get; init; }
    public FileSizeRule Size { get; init; } = FileSizeRule.Balanced;
    public required string OutputFolder { get; init; }
    public string FileNameTemplate { get; init; } = "Scan_{date}_{counter}";

    /// <summary>Resize every page to exactly this many pixels (e.g. 200 × 230 for a form). Null = keep.</summary>
    public PixelSize? ExactPixelSize { get; init; }

    /// <summary>
    /// Recognized text per page (same order as <see cref="Pages"/>). When set, PDFs get an invisible text
    /// layer so they can be searched and copied from.
    /// </summary>
    public IReadOnlyList<Core.Ocr.OcrResult?>? Ocr { get; init; }
}

public sealed record ExportedFile(string Path, long Bytes, int WidthPixels, int HeightPixels, int Dpi);

public sealed record ExportResult(IReadOnlyList<ExportedFile> Files, bool FitsTarget, int? JpegQuality, double Scale)
{
    public long TotalBytes => Files.Sum(f => f.Bytes);
}
