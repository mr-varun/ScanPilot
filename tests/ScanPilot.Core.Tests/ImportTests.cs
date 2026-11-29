using Microsoft.Extensions.Logging.Abstractions;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;
using ScanPilot.Export;
using ScanPilot.Imaging;
using ScanPilot.Import;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

public sealed class ImportTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FileImporter _importer = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Every_pdf_page_becomes_a_page_at_real_size()
    {
        // Make a 2-page A4 PDF with ScanPilot's own exporter.
        var a4 = MakeImage(PageSize.A4.WidthPixels(100), PageSize.A4.HeightPixels(100), 100, "a4.png");
        var pdf = new ExportService(NullLogger<ExportService>.Instance).Export(
            new ExportRequest
            {
                Pages = [new ExportPage(a4, 100, ColorMode.Color), new ExportPage(a4, 100, ColorMode.Color)],
                Format = OutputFormat.Pdf,
                Size = new FileSizeRule { Mode = SizeMode.High },
                OutputFolder = Path.Combine(_temp.Root, "pdf"),
                FileNameTemplate = "Two pages",
            },
            DateTime.Now,
            TestContext.Current.CancellationToken).Files[0].Path;

        var pages = await _importer.ImportAsync(pdf, Session(), TestContext.Current.CancellationToken);

        Assert.Equal(2, pages.Count);
        Assert.Equal(["Two pages p1", "Two pages p2"], pages.Select(p => p.Caption));
        Assert.All(pages, p =>
        {
            Assert.Equal(FileImporter.PdfDpi, p.Dpi);
            Assert.InRange(p.WidthPixels, PageSize.A4.WidthPixels(200) - 3, PageSize.A4.WidthPixels(200) + 3);
            Assert.True(File.Exists(p.FilePath));
        });
    }

    [Fact]
    public async Task Jpeg_photo_with_72_dpi_gets_page_sized_dpi()
    {
        var jpg = MakeImage(4000, 3000, 72, "photo.jpg");

        var page = Assert.Single(await _importer.ImportAsync(jpg, Session(), TestContext.Current.CancellationToken));

        Assert.Equal((4000, 3000), (page.WidthPixels, page.HeightPixels));
        Assert.InRange(page.Dpi, 340, 345); // 4000 px over 11.69 in
        Assert.Equal("photo", page.Caption);
        using var decoded = SKBitmap.Decode(page.FilePath);
        Assert.Equal(4000, decoded.Width);
    }

    [Fact]
    public async Task Scanned_png_keeps_its_dpi()
    {
        var png = MakeImage(1240, 1754, 150, "scan.png");

        var page = Assert.Single(await _importer.ImportAsync(png, Session(), TestContext.Current.CancellationToken));

        Assert.Equal(150, page.Dpi);
    }

    [Fact]
    public async Task Unsupported_file_gives_a_clear_message()
    {
        var path = Path.Combine(_temp.Root, "notes.docx");
        await File.WriteAllTextAsync(path, "x", TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<ScannerException>(() => _importer.ImportAsync(path, Session(), TestContext.Current.CancellationToken));

        Assert.Contains(".docx", ex.Message);
    }

    [Theory]
    [InlineData(300, 2480, 3508, 300)]
    [InlineData(72, 4000, 3000, 342.2)]
    [InlineData(96, 600, 800, 72)]
    public void Dpi_heuristic(double reported, int w, int h, double expected) =>
        Assert.Equal(expected, FileImporter.SensibleDpi(reported, w, h), 1);

    private ScanSession Session() => _temp.CreateSessionStore().CreateSession();

    private string MakeImage(int w, int h, int dpi, string name)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
        bitmap.Erase(new SKColor(230, 235, 240));
        var path = Path.Combine(_temp.Root, name);
        var bytes = name.EndsWith(".jpg", StringComparison.Ordinal) ? ImageOps.EncodeJpeg(bitmap, 80, dpi) : ImageOps.EncodePng(bitmap, dpi);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
