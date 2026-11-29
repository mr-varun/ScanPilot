using ScanPilot.Core.Scanning;

namespace ScanPilot.Core.Presets;

public static class BuiltInPresets
{
    public static ScanPreset Document { get; } = new()
    {
        Id = "document",
        Name = "Document",
        Description = "Gray PDF, 300 dpi",
        Glyph = "",
        Scan = new ScanSettings { Dpi = 300, ColorMode = ColorMode.Grayscale },
        Format = OutputFormat.Pdf,
        Size = FileSizeRule.Balanced,
        FileNameTemplate = "Document_{date}_{counter}",
        IsBuiltIn = true,
    };

    public static ScanPreset ColorDocument { get; } = new()
    {
        Id = "color-document",
        Name = "Color document",
        Description = "Color PDF, 300 dpi",
        Glyph = "",
        Scan = new ScanSettings { Dpi = 300, ColorMode = ColorMode.Color },
        Format = OutputFormat.Pdf,
        Size = FileSizeRule.Balanced,
        FileNameTemplate = "Document_{date}_{counter}",
        IsBuiltIn = true,
    };

    public static ScanPreset Photo { get; } = new()
    {
        Id = "photo",
        Name = "Photo",
        Description = "Color JPG, 600 dpi, high quality",
        Glyph = "",
        Scan = new ScanSettings { Dpi = 600, ColorMode = ColorMode.Color, PageSize = PageSize.Photo4x6 },
        Format = OutputFormat.Jpeg,
        Size = new FileSizeRule { Mode = SizeMode.High },
        FileNameTemplate = "Photo_{date}_{counter}",
        IsBuiltIn = true,
    };

    public static ScanPreset Receipt { get; } = new()
    {
        Id = "receipt",
        Name = "Receipt",
        Description = "Small gray PDF, max 300 KB",
        Glyph = "",
        Scan = new ScanSettings { Dpi = 200, ColorMode = ColorMode.Grayscale },
        Format = OutputFormat.Pdf,
        Size = FileSizeRule.Target(300 * 1024),
        FileNameTemplate = "Receipt_{date}_{counter}",
        IsBuiltIn = true,
    };

    public static ScanPreset IdCard { get; } = new()
    {
        Id = "id-card",
        Name = "ID card",
        Description = "Front + back on one page, max 200 KB",
        Glyph = "",
        Scan = new ScanSettings { Dpi = 300, ColorMode = ColorMode.Color, PageSize = PageSize.IdCard },
        Format = OutputFormat.Pdf,
        Size = FileSizeRule.Target(200 * 1024),
        FileNameTemplate = "ID_{date}_{counter}",
        IsBuiltIn = true,
    };

    public static IReadOnlyList<ScanPreset> All { get; } = [Document, ColorDocument, Photo, Receipt, IdCard];
}
