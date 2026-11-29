namespace ScanPilot.Core.Scanning;

/// <summary>Which backend talks to the device.</summary>
public enum ScannerKind
{
    Virtual,
    Wia,
    Twain,
    Escl,
    WinRt,
}

public enum ColorMode
{
    Color,
    Grayscale,
    BlackWhite,
}

public enum PaperSource
{
    Flatbed,
    Feeder,
    FeederDuplex,
}

/// <summary>Physical page size in millimetres.</summary>
public sealed record PageSize(string Name, double WidthMm, double HeightMm)
{
    public static readonly PageSize A4 = new("A4", 210, 297);
    public static readonly PageSize A5 = new("A5", 148, 210);
    public static readonly PageSize Letter = new("Letter", 215.9, 279.4);
    public static readonly PageSize Legal = new("Legal", 215.9, 355.6);
    public static readonly PageSize IdCard = new("ID card", 85.6, 54);
    public static readonly PageSize Photo4x6 = new("Photo 4×6", 101.6, 152.4);

    public static IReadOnlyList<PageSize> All { get; } = [A4, A5, Letter, Legal, IdCard, Photo4x6];

    public int WidthPixels(int dpi) => MmToPixels(WidthMm, dpi);

    public int HeightPixels(int dpi) => MmToPixels(HeightMm, dpi);

    private static int MmToPixels(double mm, int dpi) => (int)Math.Round(mm / 25.4 * dpi);

    public override string ToString() => Name;
}

public sealed record ScannerCapabilities(
    IReadOnlyList<int> Resolutions,
    IReadOnlyList<ColorMode> ColorModes,
    IReadOnlyList<PaperSource> Sources)
{
    /// <summary>Used until the device has been asked: what nearly every scanner supports.</summary>
    public static ScannerCapabilities CommonDefaults { get; } = new(
        [100, 150, 200, 300, 600],
        [ColorMode.Color, ColorMode.Grayscale, ColorMode.BlackWhite],
        [PaperSource.Flatbed]);

    public bool SupportsDuplex => Sources.Contains(PaperSource.FeederDuplex);

    public bool SupportsFeeder => Sources.Contains(PaperSource.Feeder) || SupportsDuplex;
}

/// <summary>A device found during discovery.</summary>
public sealed record ScannerInfo(string Id, string Name, ScannerKind Kind, ScannerCapabilities Capabilities)
{
    /// <summary>The same scanner can appear twice (WIA and TWAIN driver), so TWAIN ones are labelled.</summary>
    public string DisplayName => Kind switch
    {
        ScannerKind.Virtual => $"{Name} (test)",
        ScannerKind.Twain => $"{Name} (TWAIN)",
        ScannerKind.Escl => $"{Name} (network)",
        _ => Name,
    };

    public override string ToString() => DisplayName;
}

/// <summary>Settings for a single acquisition run.</summary>
public sealed record ScanSettings
{
    public int Dpi { get; init; } = 300;
    public ColorMode ColorMode { get; init; } = ColorMode.Grayscale;
    public PaperSource Source { get; init; } = PaperSource.Flatbed;
    public PageSize PageSize { get; init; } = PageSize.A4;

    /// <summary>-100..100, 0 = device default.</summary>
    public int Brightness { get; init; }

    /// <summary>-100..100, 0 = device default.</summary>
    public int Contrast { get; init; }

    /// <summary>
    /// Show the scanner maker's own settings window (TWAIN), like Photoshop's File → Import.
    /// Some older drivers only work this way.
    /// </summary>
    public bool UseDriverDialog { get; init; }
}

/// <summary>One acquired page, already written to disk (pages are never held in RAM).</summary>
public sealed record ScannedPage(int Index, string FilePath, int WidthPixels, int HeightPixels, int Dpi, ColorMode ColorMode)
{
    public bool IsBackSide { get; init; }

    /// <summary>What this page is, when known (e.g. "Photo", "Signature" for areas cut from one scan).</summary>
    public string? Caption { get; init; }
}

/// <summary>A box drawn on the preview: one area of the glass to turn into its own page.</summary>
public sealed record ScanArea(Editing.CropRect Rect, string Caption);
