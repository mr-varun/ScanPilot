using ScanPilot.Core.Editing;
using ScanPilot.Core.Scanning;
using ScanPilot.Drivers.Virtual;
using ScanPilot.Imaging;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

/// <summary>Preview → boxes → one scan → one page per box.</summary>
public sealed class AreaScanTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly VirtualScannerDriver _driver = new(new VirtualScannerOptions
    {
        PageDelay = TimeSpan.Zero,
        FlatbedScene = VirtualScene.PhotoAndSignature,
    });

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(ColorMode.Color)]
    [InlineData(ColorMode.Grayscale)]
    public async Task Auto_detect_finds_photo_and_signature_on_a_low_res_preview(ColorMode mode)
    {
        var preview = await ScanAsync(new ScanSettings { Dpi = 75, ColorMode = mode });

        var areas = AreaDetector.Detect(preview.FilePath);

        Assert.Equal(2, areas.Count);
        AssertCovers(areas[0], VirtualScannerDriver.PhotoBounds(PageSize.A4));
        AssertCovers(areas[1], VirtualScannerDriver.SignatureInkBounds(PageSize.A4));
    }

    [Fact]
    public void Empty_glass_has_no_areas()
    {
        using var blank = new SKBitmap(new SKImageInfo(600, 800, SKColorType.Gray8, SKAlphaType.Opaque));
        blank.Erase(new SKColor(250, 250, 250));

        Assert.Empty(AreaDetector.Detect(blank));
    }

    [Fact]
    public void A_full_page_document_is_not_split_into_lines()
    {
        // Text lines are joined into one block, not dozens of tiny areas.
        using var page = new SKBitmap(new SKImageInfo(600, 800, SKColorType.Gray8, SKAlphaType.Opaque));
        page.Erase(SKColors.White);
        using (var canvas = new SKCanvas(page))
        using (var ink = new SKPaint { Color = SKColors.Black, StrokeWidth = 2 })
        {
            for (var y = 60; y < 740; y += 12)
            {
                canvas.DrawLine(60, y, 540, y, ink);
            }
        }

        Assert.Single(AreaDetector.Detect(page));
    }

    [Fact]
    public async Task One_high_res_scan_becomes_one_page_per_box()
    {
        var preview = await ScanAsync(new ScanSettings { Dpi = 75, ColorMode = ColorMode.Color });
        var boxes = AreaDetector.Detect(preview.FilePath);
        var areas = new[] { new ScanArea(boxes[0], "Photo"), new ScanArea(boxes[1], "Signature") };

        var full = await ScanAsync(new ScanSettings { Dpi = 300, ColorMode = ColorMode.Color });
        var session = _temp.CreateSessionStore().CreateSession();
        var pages = AreaExtractor.Extract(full, areas, () => session.NewPagePath(".png"));

        Assert.Equal(["Photo", "Signature"], pages.Select(p => p.Caption));
        Assert.All(pages, p => Assert.Equal(300, p.Dpi));

        // The photo is 35 × 45 mm: at 300 dpi about 413 × 531 px, plus a small margin.
        var photo = pages[0];
        Assert.InRange(photo.WidthPixels, 413, 413 + 120);
        Assert.InRange(photo.HeightPixels, 531, 531 + 120);
        using var decoded = SKBitmap.Decode(photo.FilePath);
        Assert.Equal((photo.WidthPixels, photo.HeightPixels), (decoded.Width, decoded.Height));
    }

    [Theory]
    [InlineData(35, 45, 0.03, "Photo")]
    [InlineData(60, 22, 0.02, "Signature")]
    [InlineData(85.6, 54, 0.07, "ID card")]
    [InlineData(210, 297, 0.9, "Document")]
    [InlineData(100, 100, 0.1, null)]
    public void Boxes_are_named_by_their_shape(double w, double h, double area, string? expected) =>
        Assert.Equal(expected, CropAspect.GuessCaption(w, h, area));

    private static void AssertCovers(CropRect found, (float X, float Y, float W, float H) item)
    {
        const double slack = 0.04;
        Assert.True(found.X <= item.X + 0.005 && found.Y <= item.Y + 0.005, $"starts too late: {found}");
        Assert.True(found.X + found.Width >= item.X + item.W - 0.005 && found.Y + found.Height >= item.Y + item.H - 0.01, $"ends too early: {found}");
        Assert.True(found.X >= item.X - slack && found.Y >= item.Y - slack, $"too much margin: {found}");
        Assert.True(found.Width <= item.W + (2 * slack) && found.Height <= item.H + (2 * slack), $"too big: {found}");
    }

    private async Task<ScannedPage> ScanAsync(ScanSettings settings)
    {
        var session = _temp.CreateSessionStore().CreateSession();
        ScannedPage? page = null;
        await foreach (var p in _driver.ScanAsync(VirtualScannerDriver.Device, settings, session, TestContext.Current.CancellationToken))
        {
            page = p;
        }

        return page!;
    }
}
