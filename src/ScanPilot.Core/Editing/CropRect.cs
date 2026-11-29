namespace ScanPilot.Core.Editing;

/// <summary>A crop area in normalized coordinates (0..1), so it is independent of zoom and DPI.</summary>
public readonly record struct CropRect(double X, double Y, double Width, double Height)
{
    public static CropRect Full { get; } = new(0, 0, 1, 1);

    public bool IsFull => X <= 0.0005 && Y <= 0.0005 && Width >= 0.999 && Height >= 0.999;

    public CropRect Clamp()
    {
        var x = Math.Clamp(X, 0, 1);
        var y = Math.Clamp(Y, 0, 1);
        return new CropRect(x, y, Math.Clamp(Width, 0, 1 - x), Math.Clamp(Height, 0, 1 - y));
    }

    /// <summary>Pixel rectangle (x, y, w, h) inside an image of the given size; always at least 1×1.</summary>
    public (int X, int Y, int Width, int Height) ToPixels(int imageWidth, int imageHeight)
    {
        var c = Clamp();
        var x = (int)Math.Round(c.X * imageWidth);
        var y = (int)Math.Round(c.Y * imageHeight);
        var w = Math.Max(1, Math.Min(imageWidth - x, (int)Math.Round(c.Width * imageWidth)));
        var h = Math.Max(1, Math.Min(imageHeight - y, (int)Math.Round(c.Height * imageHeight)));
        return (Math.Min(x, imageWidth - 1), Math.Min(y, imageHeight - 1), w, h);
    }
}

/// <summary>
/// A crop shape. <see cref="Ratio"/> is width ÷ height, or null for free cropping.
/// <see cref="ShortName"/> labels pages cut out with this shape ("Photo", "Signature").
/// </summary>
public sealed record CropAspect(string Name, double? WidthMm, double? HeightMm, string? Short = null)
{
    public double? Ratio => WidthMm is { } w && HeightMm is { } h ? w / h : null;

    public string ShortName => Short ?? Name;

    public static CropAspect Free { get; } = new("Free", null, null, "Area");

    public static IReadOnlyList<CropAspect> All { get; } =
    [
        Free,
        new("Passport photo 3.5 × 4.5 cm", 35, 45, "Photo"),
        new("Stamp photo 2.5 × 3 cm", 25, 30, "Stamp photo"),
        new("US / visa photo 2 × 2 in", 50.8, 50.8, "Visa photo"),
        new("Square 1 : 1", 1, 1, "Square"),
        new("Signature 3.5 × 1.5 cm", 35, 15, "Signature"),
        new("A4 portrait", 210, 297, "A4"),
        new("ID card", 85.6, 54, "ID card"),
        new("Photo 4 × 6 in", 101.6, 152.4, "Photo"),
    ];

    public override string ToString() => Name;

    /// <summary>
    /// Names a free-drawn or auto-detected box from its shape: tall small boxes are photos, long thin
    /// ones signatures, card-shaped ones ID cards, big ones documents. Null when unsure.
    /// </summary>
    /// <param name="widthPx">Box width in image pixels (any consistent unit).</param>
    /// <param name="heightPx">Box height in the same unit.</param>
    /// <param name="areaFraction">Box area ÷ glass area.</param>
    public static string? GuessCaption(double widthPx, double heightPx, double areaFraction)
    {
        if (widthPx <= 0 || heightPx <= 0)
        {
            return null;
        }

        var ratio = widthPx / heightPx;
        return ratio switch
        {
            _ when areaFraction > 0.25 => "Document",
            >= 2.0 => "Signature",
            >= 0.65 and <= 0.92 => "Photo",
            >= 1.45 and <= 1.75 => "ID card",
            _ => null,
        };
    }
}
