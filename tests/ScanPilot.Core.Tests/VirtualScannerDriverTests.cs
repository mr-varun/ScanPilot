using ScanPilot.Core.Scanning;
using ScanPilot.Drivers.Virtual;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

public sealed class VirtualScannerDriverTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly VirtualScannerDriver _driver = new(new VirtualScannerOptions { PageDelay = TimeSpan.Zero, FeederPageCount = 3 });

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Discover_returns_the_virtual_device()
    {
        var devices = await _driver.DiscoverAsync(TestContext.Current.CancellationToken);

        var device = Assert.Single(devices);
        Assert.Equal(ScannerKind.Virtual, device.Kind);
        Assert.True(device.Capabilities.SupportsDuplex);
    }

    [Theory]
    [InlineData(PaperSource.Flatbed, 1)]
    [InlineData(PaperSource.Feeder, 3)]
    [InlineData(PaperSource.FeederDuplex, 6)]
    public async Task Scan_yields_expected_page_count(PaperSource source, int expected)
    {
        var pages = await ScanAllAsync(new ScanSettings { Dpi = 75, Source = source });

        Assert.Equal(expected, pages.Count);
        Assert.Equal(Enumerable.Range(1, expected), pages.Select(p => p.Index));
        Assert.All(pages, p => Assert.True(File.Exists(p.FilePath)));
    }

    [Fact]
    public async Task Duplex_alternates_front_and_back()
    {
        var pages = await ScanAllAsync(new ScanSettings { Dpi = 75, Source = PaperSource.FeederDuplex });

        Assert.Equal([false, true, false, true, false, true], pages.Select(p => p.IsBackSide));
    }

    [Theory]
    [InlineData(150, ColorMode.Color)]
    [InlineData(300, ColorMode.Grayscale)]
    [InlineData(75, ColorMode.BlackWhite)]
    public async Task Page_pixels_match_page_size_and_dpi(int dpi, ColorMode mode)
    {
        var settings = new ScanSettings { Dpi = dpi, ColorMode = mode, PageSize = PageSize.A4 };

        var page = Assert.Single(await ScanAllAsync(settings));

        Assert.Equal(PageSize.A4.WidthPixels(dpi), page.WidthPixels);
        Assert.Equal(PageSize.A4.HeightPixels(dpi), page.HeightPixels);
        using var decoded = SKBitmap.Decode(page.FilePath);
        Assert.Equal(page.WidthPixels, decoded.Width);
        Assert.Equal(page.HeightPixels, decoded.Height);
    }

    [Fact]
    public async Task Black_and_white_pages_contain_only_pure_black_or_white()
    {
        var page = Assert.Single(await ScanAllAsync(new ScanSettings { Dpi = 75, ColorMode = ColorMode.BlackWhite }));

        using var bitmap = SKBitmap.Decode(page.FilePath);
        var distinct = bitmap.Pixels.Select(p => p.Red).Distinct().ToHashSet();
        Assert.Subset(new HashSet<byte> { 0, 255 }, distinct);
    }

    [Fact]
    public async Task Unsupported_dpi_throws_a_user_friendly_error()
    {
        var ex = await Assert.ThrowsAsync<ScannerException>(() => ScanAllAsync(new ScanSettings { Dpi = 1200 }));
        Assert.Contains("1200", ex.Message);
    }

    [Fact]
    public async Task Scan_can_be_cancelled()
    {
        var slow = new VirtualScannerDriver(new VirtualScannerOptions { PageDelay = TimeSpan.FromSeconds(30) });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var session = _temp.CreateSessionStore().CreateSession();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in slow.ScanAsync(VirtualScannerDriver.Device, new ScanSettings(), session, cts.Token))
            {
            }
        });
    }

    private async Task<List<ScannedPage>> ScanAllAsync(ScanSettings settings)
    {
        var session = _temp.CreateSessionStore().CreateSession();
        var pages = new List<ScannedPage>();
        await foreach (var page in _driver.ScanAsync(VirtualScannerDriver.Device, settings, session, TestContext.Current.CancellationToken))
        {
            pages.Add(page);
        }

        return pages;
    }
}
