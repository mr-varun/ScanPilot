namespace ScanPilot.Core.Printing;

/// <summary>Paper a print sheet is made for. Sizes are portrait (width ≤ height).</summary>
public sealed record SheetSize(string Name, double WidthMm, double HeightMm)
{
    public static SheetSize Photo4x6 { get; } = new("4 × 6 in photo paper", 101.6, 152.4);

    public static SheetSize Photo5x7 { get; } = new("5 × 7 in photo paper", 127, 177.8);

    public static SheetSize A4 { get; } = new("A4", 210, 297);

    public static SheetSize Letter { get; } = new("Letter", 215.9, 279.4);

    public static IReadOnlyList<SheetSize> All { get; } = [Photo4x6, Photo5x7, A4, Letter];

    public override string ToString() => Name;
}

/// <summary>Where each copy goes on the sheet, in millimetres from the top-left corner.</summary>
public sealed record SheetLayout(
    SheetSize Sheet,
    bool Landscape,
    double PhotoWidthMm,
    double PhotoHeightMm,
    IReadOnlyList<(double X, double Y)> Positions)
{
    public double WidthMm => Landscape ? Sheet.HeightMm : Sheet.WidthMm;

    public double HeightMm => Landscape ? Sheet.WidthMm : Sheet.HeightMm;

    public int Count => Positions.Count;
}

/// <summary>Packs as many copies of a photo as fit on a sheet, centred, with gaps for cutting.</summary>
public static class SheetPlanner
{
    public const double DefaultMarginMm = 3;
    public const double DefaultGapMm = 2;

    /// <summary>The most copies that fit (trying both orientations).</summary>
    public static int Capacity(SheetSize sheet, double photoWidthMm, double photoHeightMm, double marginMm = DefaultMarginMm, double gapMm = DefaultGapMm) =>
        Math.Max(
            Size(Grid(sheet.WidthMm, sheet.HeightMm, photoWidthMm, photoHeightMm, marginMm, gapMm)),
            Size(Grid(sheet.HeightMm, sheet.WidthMm, photoWidthMm, photoHeightMm, marginMm, gapMm)));

    /// <param name="copies">How many to place; null or more than fit = fill the sheet.</param>
    public static SheetLayout Plan(
        SheetSize sheet,
        double photoWidthMm,
        double photoHeightMm,
        int? copies = null,
        double marginMm = DefaultMarginMm,
        double gapMm = DefaultGapMm)
    {
        if (photoWidthMm <= 0 || photoHeightMm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(photoWidthMm), "Photo size must be positive.");
        }

        var portrait = Grid(sheet.WidthMm, sheet.HeightMm, photoWidthMm, photoHeightMm, marginMm, gapMm);
        var landscape = Grid(sheet.HeightMm, sheet.WidthMm, photoWidthMm, photoHeightMm, marginMm, gapMm);
        var useLandscape = Size(landscape) > Size(portrait);
        var (cols, rows) = useLandscape ? landscape : portrait;
        if (cols * rows == 0)
        {
            throw new ArgumentException($"A {photoWidthMm:0.#} × {photoHeightMm:0.#} mm photo does not fit on {sheet.Name}.");
        }

        var count = Math.Clamp(copies ?? int.MaxValue, 1, cols * rows);
        var usedRows = (int)Math.Ceiling(count / (double)cols);
        var usedCols = Math.Min(cols, count);

        double sheetW = useLandscape ? sheet.HeightMm : sheet.WidthMm;
        double sheetH = useLandscape ? sheet.WidthMm : sheet.HeightMm;
        var gridW = (usedCols * photoWidthMm) + ((usedCols - 1) * gapMm);
        var gridH = (usedRows * photoHeightMm) + ((usedRows - 1) * gapMm);
        var left = (sheetW - gridW) / 2;
        var top = (sheetH - gridH) / 2;

        var positions = new List<(double, double)>(count);
        for (var i = 0; i < count; i++)
        {
            var row = i / cols;
            var col = i % cols;
            positions.Add((left + (col * (photoWidthMm + gapMm)), top + (row * (photoHeightMm + gapMm))));
        }

        return new SheetLayout(sheet, useLandscape, photoWidthMm, photoHeightMm, positions);
    }

    private static (int Cols, int Rows) Grid(double sheetW, double sheetH, double photoW, double photoH, double margin, double gap)
    {
        var cols = (int)Math.Floor((sheetW - (2 * margin) + gap) / (photoW + gap) + 1e-9);
        var rows = (int)Math.Floor((sheetH - (2 * margin) + gap) / (photoH + gap) + 1e-9);
        return (Math.Max(0, cols), Math.Max(0, rows));
    }

    private static int Size((int Cols, int Rows) grid) => grid.Cols * grid.Rows;
}
