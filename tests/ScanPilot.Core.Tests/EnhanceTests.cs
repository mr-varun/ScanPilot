using ScanPilot.Core.Scanning;
using ScanPilot.Drivers.Virtual;
using ScanPilot.Imaging;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

public sealed class EnhanceTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(1.5f)]
    [InlineData(-2.5f)]
    [InlineData(4f)]
    public async Task Skew_of_a_text_page_is_found(float skew)
    {
        using var page = await ScanVirtualAsync(skew);

        var estimate = PageAnalysis.EstimateSkew(page);

        Assert.InRange(estimate, skew - 0.3, skew + 0.3);
    }

    [Fact]
    public async Task Straightened_page_measures_straight()
    {
        using var page = await ScanVirtualAsync(3f);

        using var straight = PageAnalysis.Straighten(page)!;

        Assert.Equal((page.Width, page.Height), (straight.Width, straight.Height));
        Assert.InRange(PageAnalysis.EstimateSkew(straight), -0.3, 0.3);
    }

    [Fact]
    public async Task Straight_page_is_left_alone()
    {
        using var page = await ScanVirtualAsync(0f);
        Assert.Null(PageAnalysis.Straighten(page));
    }

    [Fact]
    public async Task Blank_and_text_pages_are_told_apart()
    {
        using var text = await ScanVirtualAsync(0f);
        using var blank = new SKBitmap(new SKImageInfo(800, 1100, SKColorType.Gray8, SKAlphaType.Opaque));
        blank.Erase(new SKColor(246, 246, 246));
        // Scanner noise and an edge shadow must not count as content.
        blank.SetPixel(400, 500, SKColors.Black);
        using (var canvas = new SKCanvas(blank))
        using (var shadow = new SKPaint { Color = new SKColor(90, 90, 90) })
        {
            canvas.DrawRect(0, 0, 20, 1100, shadow);
        }

        Assert.False(PageAnalysis.IsBlank(text));
        Assert.True(PageAnalysis.IsBlank(blank));
    }

    [Fact]
    public void Whiten_background_turns_gray_paper_white_and_keeps_ink_dark()
    {
        using var page = new SKBitmap(new SKImageInfo(400, 400, SKColorType.Gray8, SKAlphaType.Opaque));
        page.Erase(new SKColor(200, 200, 200)); // dull, grayish scan
        using (var canvas = new SKCanvas(page))
        using (var ink = new SKPaint { Color = new SKColor(70, 70, 70) })
        {
            canvas.DrawRect(50, 50, 300, 20, ink);
        }

        using var result = ImageFilters.Apply(page, new Adjustments { WhitenBackground = true });

        Assert.True(result.GetPixel(10, 10).Red >= 250, $"paper is {result.GetPixel(10, 10).Red}");
        Assert.True(result.GetPixel(100, 60).Red <= 20, $"ink is {result.GetPixel(100, 60).Red}");
    }

    [Fact]
    public void Black_and_white_mode_uses_an_automatic_threshold()
    {
        using var page = new SKBitmap(new SKImageInfo(200, 200, SKColorType.Rgba8888, SKAlphaType.Opaque));
        page.Erase(new SKColor(180, 190, 200));
        using (var canvas = new SKCanvas(page))
        using (var ink = new SKPaint { Color = new SKColor(120, 100, 90) })
        {
            canvas.DrawRect(20, 20, 100, 100, ink);
        }

        using var bw = ImageFilters.Apply(page, new Adjustments { Mode = FilterMode.BlackWhite });

        Assert.Equal(SKColorType.Gray8, bw.ColorType);
        Assert.Equal(255, bw.GetPixel(150, 150).Red);
        Assert.Equal(0, bw.GetPixel(50, 50).Red);
    }

    [Fact]
    public void Brightness_contrast_and_grayscale_move_pixels_the_right_way()
    {
        using var page = new SKBitmap(new SKImageInfo(10, 10, SKColorType.Rgba8888, SKAlphaType.Opaque));
        page.Erase(new SKColor(100, 150, 200));

        using var brighter = ImageFilters.Apply(page, new Adjustments { Brightness = 40 });
        using var gray = ImageFilters.Apply(page, new Adjustments { Mode = FilterMode.Grayscale });
        using var same = ImageFilters.Apply(page, Adjustments.None);

        Assert.True(brighter.GetPixel(5, 5).Red > 130);
        Assert.Equal(SKColorType.Gray8, gray.ColorType);
        Assert.Equal(page.GetPixel(5, 5), same.GetPixel(5, 5));
    }

    [Fact]
    public void Otsu_splits_two_clusters()
    {
        var histogram = new int[256];
        histogram[40] = 1000;
        histogram[220] = 3000;
        var t = ImageFilters.OtsuThreshold(histogram);
        Assert.InRange(t, 41, 220);
    }

    [Fact]
    public async Task Auto_crop_finds_the_photo_on_an_empty_glass()
    {
        var driver = new VirtualScannerDriver(new VirtualScannerOptions { PageDelay = TimeSpan.Zero, FlatbedScene = VirtualScene.PhotoAndSignature });
        var session = _temp.CreateSessionStore().CreateSession();
        ScannedPage? scan = null;
        await foreach (var p in driver.ScanAsync(VirtualScannerDriver.Device, new ScanSettings { Dpi = 150, ColorMode = ColorMode.Color }, session, TestContext.Current.CancellationToken))
        {
            scan = p;
        }

        using var bitmap = ImageOps.Load(scan!.FilePath);
        var crop = PageAnalysis.FindContent(bitmap);

        Assert.NotNull(crop);
        Assert.True(crop.Value.Width < 0.8 && crop.Value.Height < 0.8, crop.ToString());
    }

    private async Task<SKBitmap> ScanVirtualAsync(float skew)
    {
        var driver = new VirtualScannerDriver(new VirtualScannerOptions { PageDelay = TimeSpan.Zero, SkewDegrees = skew });
        var session = _temp.CreateSessionStore().CreateSession();
        ScannedPage? page = null;
        await foreach (var p in driver.ScanAsync(VirtualScannerDriver.Device, new ScanSettings { Dpi = 150 }, session, TestContext.Current.CancellationToken))
        {
            page = p;
        }

        return ImageOps.Load(page!.FilePath);
    }
}
