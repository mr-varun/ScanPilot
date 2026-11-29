using ScanPilot.Core.Printing;
using SkiaSharp;

namespace ScanPilot.Imaging;

/// <summary>Draws a print sheet (e.g. 8 passport photos on 4 × 6 in) at real size.</summary>
public static class PrintSheetRenderer
{
    public const int DefaultDpi = 300;

    /// <summary>Renders and saves the sheet as PNG (with DPI set). Returns its pixel size.</summary>
    public static (int Width, int Height) RenderToFile(string photoPath, SheetLayout layout, string outputPath, bool cutLines = true, int dpi = DefaultDpi)
    {
        using var photo = ImageOps.Load(photoPath);
        using var sheet = Render(photo, layout, cutLines, dpi);
        ImageOps.SavePng(sheet, outputPath, dpi);
        return (sheet.Width, sheet.Height);
    }

    public static SKBitmap Render(SKBitmap photo, SheetLayout layout, bool cutLines = true, int dpi = DefaultDpi)
    {
        var width = MmToPx(layout.WidthMm, dpi);
        var height = MmToPx(layout.HeightMm, dpi);
        var cellW = MmToPx(layout.PhotoWidthMm, dpi);
        var cellH = MmToPx(layout.PhotoHeightMm, dpi);

        // The photo is fitted to the cell once ("cover": fill the cell, trim the overflow evenly).
        using var cell = Cover(photo, cellW, cellH);
        using var cellImage = SKImage.FromBitmap(cell);

        var sheet = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(SKColors.White);
        using var line = new SKPaint { Color = new SKColor(170, 170, 170), StrokeWidth = Math.Max(1, dpi / 300f), IsAntialias = false, Style = SKPaintStyle.Stroke };

        foreach (var (x, y) in layout.Positions)
        {
            var left = MmToPx(x, dpi);
            var top = MmToPx(y, dpi);
            canvas.DrawImage(cellImage, left, top, SKSamplingOptions.Default);
            if (cutLines)
            {
                canvas.DrawRect(left - 1, top - 1, cellW + 1, cellH + 1, line);
            }
        }

        return sheet;
    }

    private static SKBitmap Cover(SKBitmap photo, int width, int height)
    {
        var scale = Math.Max((double)width / photo.Width, (double)height / photo.Height);
        var srcW = width / scale;
        var srcH = height / scale;
        var crop = new Core.Editing.CropRect(
            (photo.Width - srcW) / 2 / photo.Width,
            (photo.Height - srcH) / 2 / photo.Height,
            srcW / photo.Width,
            srcH / photo.Height);
        using var trimmed = ImageOps.Crop(photo, crop);
        using var color = trimmed.ColorType == SKColorType.Rgba8888 ? trimmed.Copy() : trimmed.Copy(SKColorType.Rgba8888);
        return ImageOps.Resize(color, width, height);
    }

    private static int MmToPx(double mm, int dpi) => (int)Math.Round(mm / 25.4 * dpi);
}
