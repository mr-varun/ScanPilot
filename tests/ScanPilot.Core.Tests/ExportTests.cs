using Microsoft.Extensions.Logging.Abstractions;
using PdfSharp.Pdf.IO;
using ScanPilot.Core.Export;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;
using ScanPilot.Drivers.Virtual;
using ScanPilot.Export;
using ScanPilot.Imaging;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

public sealed class ExportTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 29, 14, 30, 5);
    private readonly TempFolder _temp = new();
    private readonly ExportService _export = new(NullLogger<ExportService>.Instance);

    public void Dispose() => _temp.Dispose();

    private string OutputFolder => Path.Combine(_temp.Root, "out");

    [Fact]
    public async Task Jpeg_with_target_size_fits_and_keeps_dpi()
    {
        var pages = await ScanAsync(new ScanSettings { Dpi = 300, ColorMode = ColorMode.Color });

        var result = Export(pages, OutputFormat.Jpeg, FileSizeRule.Target(100 * 1024));

        var file = Assert.Single(result.Files);
        Assert.True(result.FitsTarget);
        Assert.True(new FileInfo(file.Path).Length <= 100 * 1024, $"{file.Bytes} bytes");
        Assert.Equal(file.Dpi, ImageDpi.ReadJpeg(File.ReadAllBytes(file.Path)));
        Assert.EndsWith("Scan_2026-11-29_001.jpg", file.Path);
    }

    [Fact]
    public async Task Exact_pixel_size_for_online_forms()
    {
        var pages = await ScanAsync(new ScanSettings { Dpi = 300, ColorMode = ColorMode.Color });
        var rule = FileSizeRule.Target(20 * 1024) with { KeepPixelSize = true };

        var result = Export(pages, OutputFormat.Jpeg, rule, exact: new PixelSize(200, 230));

        var file = Assert.Single(result.Files);
        using var decoded = SKBitmap.Decode(file.Path);
        Assert.Equal((200, 230), (decoded.Width, decoded.Height));
        Assert.True(file.Bytes <= 20 * 1024);
        Assert.Equal(1.0, result.Scale, 6);
    }

    [Fact]
    public async Task Pdf_keeps_physical_page_size_and_fits_target()
    {
        var pages = await ScanAsync(new ScanSettings { Dpi = 300, ColorMode = ColorMode.Grayscale, Source = PaperSource.Feeder });

        var result = Export(pages, OutputFormat.Pdf, FileSizeRule.Target(250 * 1024));

        var file = Assert.Single(result.Files);
        Assert.True(result.FitsTarget);
        Assert.True(file.Bytes <= 250 * 1024);
        using var pdf = PdfReader.Open(file.Path, PdfDocumentOpenMode.Import);
        Assert.Equal(3, pdf.PageCount);
        Assert.Equal(595.3, pdf.Pages[0].Width.Point, 0); // A4 width in points, whatever the pixel scale
        Assert.Equal(841.9, pdf.Pages[0].Height.Point, 0);
    }

    [Fact]
    public async Task Black_and_white_pdf_is_lossless_and_small()
    {
        var pages = await ScanAsync(new ScanSettings { Dpi = 200, ColorMode = ColorMode.BlackWhite });

        var result = Export(pages, OutputFormat.Pdf, FileSizeRule.Balanced);

        Assert.Null(result.JpegQuality);
        Assert.True(result.TotalBytes < 150 * 1024, $"{result.TotalBytes} bytes");
    }

    [Fact]
    public async Task Multi_page_images_get_page_suffixes_and_do_not_overwrite()
    {
        var pages = await ScanAsync(new ScanSettings { Dpi = 75, Source = PaperSource.Feeder });

        var first = Export(pages, OutputFormat.Png, new FileSizeRule { Mode = SizeMode.Original });
        var second = Export(pages, OutputFormat.Png, new FileSizeRule { Mode = SizeMode.Original });

        Assert.Equal(["Scan_2026-11-29_001_p1.png", "Scan_2026-11-29_001_p2.png", "Scan_2026-11-29_001_p3.png"], first.Files.Select(f => Path.GetFileName(f.Path)));
        Assert.All(second.Files, f => Assert.Contains("_002_", Path.GetFileName(f.Path)));
    }

    [Fact]
    public async Task Small_mode_caps_dpi_at_150()
    {
        var pages = await ScanAsync(new ScanSettings { Dpi = 300, ColorMode = ColorMode.Grayscale });

        var result = Export(pages, OutputFormat.Jpeg, new FileSizeRule { Mode = SizeMode.Small });

        var file = Assert.Single(result.Files);
        Assert.Equal(150, file.Dpi);
        Assert.Equal(PageSize.A4.WidthPixels(150), file.WidthPixels);
    }

    [Fact]
    public async Task Large_batches_skip_the_cache_but_export_the_same()
    {
        var pages = await ScanAsync(new ScanSettings { Dpi = 75, Source = PaperSource.Feeder });
        var request = Request(pages, OutputFormat.Pdf, FileSizeRule.Balanced);

        using var tiny = new PageSource(request, memoryBudgetBytes: 1);
        Assert.False(tiny.UsesCache);
        using var page = tiny.Get(0, 1.0);
        Assert.Equal(PageSize.A4.WidthPixels(75), page.Bitmap.Width);
    }

    [Fact]
    public void File_names_expand_tokens_and_strip_bad_characters()
    {
        Assert.Equal("Inv_2026-11-29_143005_007", FileNamer.Expand("Inv_{date}_{time}_{counter}", Now, 7));
        Assert.Equal("a_b_c", FileNamer.Sanitize("a/b:c"));
        Assert.Equal("Scan", FileNamer.Sanitize("  ...  "));
    }

    [Fact]
    public void Template_without_counter_gets_numbered_copy()
    {
        Directory.CreateDirectory(OutputFolder);
        File.WriteAllText(Path.Combine(OutputFolder, "Photo.jpg"), "x");

        var name = FileNamer.NextAvailable(OutputFolder, "Photo", Now, [""], ".jpg");

        Assert.Equal("Photo (2)", name);
    }

    private ExportResult Export(IReadOnlyList<ExportPage> pages, OutputFormat format, FileSizeRule rule, PixelSize? exact = null) =>
        _export.Export(Request(pages, format, rule, exact), Now, TestContext.Current.CancellationToken);

    private ExportRequest Request(IReadOnlyList<ExportPage> pages, OutputFormat format, FileSizeRule rule, PixelSize? exact = null) => new()
    {
        Pages = pages,
        Format = format,
        Size = rule,
        OutputFolder = OutputFolder,
        ExactPixelSize = exact,
    };

    private async Task<List<ExportPage>> ScanAsync(ScanSettings settings)
    {
        var driver = new VirtualScannerDriver(new VirtualScannerOptions { PageDelay = TimeSpan.Zero, FeederPageCount = 3 });
        var session = _temp.CreateSessionStore().CreateSession();
        var pages = new List<ExportPage>();
        await foreach (var p in driver.ScanAsync(VirtualScannerDriver.Device, settings, session, TestContext.Current.CancellationToken))
        {
            pages.Add(new ExportPage(p.FilePath, p.Dpi, p.ColorMode));
        }

        return pages;
    }
}
