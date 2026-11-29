using ScanPilot.Core.Presets;
using ScanPilot.Drivers.Wia;
using ScanPilot.Export;

namespace ScanPilot.Core.Tests;

public sealed class SizeFitterAndWiaTests
{
    // Fake encoder: size grows with quality and with pixel area, like a real JPEG.
    private static byte[] Fake(int quality, double scale) => new byte[(int)(quality * 1000 * scale * scale)];

    [Fact]
    public void Without_target_the_mode_quality_is_used_once()
    {
        var calls = 0;
        var fit = SizeFitter.Run(new FileSizeRule { Mode = SizeMode.High }, (q, s) => { calls++; return Fake(q, s); }, usesQuality: true);

        Assert.Equal(90, fit.Quality);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Picks_highest_quality_that_fits_at_full_size()
    {
        var fit = SizeFitter.Run(FileSizeRule.Target(60_000), Fake, usesQuality: true);

        Assert.True(fit.Fits);
        Assert.Equal(1.0, fit.Scale);
        Assert.Equal(60, fit.Quality);
    }

    [Fact]
    public void Prefers_smaller_pixels_over_ugly_quality()
    {
        // 30 KB would need quality 30 at full size; shrinking keeps quality ≥ 45.
        var fit = SizeFitter.Run(FileSizeRule.Target(30_000), Fake, usesQuality: true);

        Assert.True(fit.Fits);
        Assert.True(fit.Quality >= SizeFitter.GoodQualityFloor);
        Assert.True(fit.Scale < 1.0);
        Assert.True(Fake(fit.Quality, fit.Scale).Length <= 30_000);
    }

    [Fact]
    public void Keep_pixel_size_only_lowers_quality()
    {
        var rule = FileSizeRule.Target(30_000) with { KeepPixelSize = true };

        var fit = SizeFitter.Run(rule, Fake, usesQuality: true);

        Assert.Equal(1.0, fit.Scale);
        Assert.Equal(30, fit.Quality);
    }

    [Fact]
    public void Impossible_target_returns_smallest_attempt_marked_as_not_fitting()
    {
        var fit = SizeFitter.Run(FileSizeRule.Target(10), Fake, usesQuality: true);

        Assert.False(fit.Fits);
        Assert.Equal(SizeFitter.LastResortQuality, fit.Quality);
        Assert.Equal(SizeFitter.ScaleSteps[^1], fit.Scale);
    }

    [Fact]
    public void Lossless_output_only_shrinks()
    {
        var fit = SizeFitter.Run(FileSizeRule.Target(50_000), (_, s) => Fake(100, s), usesQuality: false);

        Assert.True(fit.Fits);
        Assert.Equal(0.7, fit.Scale);
    }

    [Fact]
    public void Wia_range_maps_to_standard_resolutions()
    {
        var list = WiaScannerDriver.ResolutionsFrom(WiaValueSet.Range(50, 600, 1));
        Assert.Equal([75, 100, 150, 200, 240, 300, 400, 600], list);
    }

    [Fact]
    public void Wia_list_is_used_as_is()
    {
        var list = WiaScannerDriver.ResolutionsFrom(WiaValueSet.List([1200, 300, 600, 150]));
        Assert.Equal([150, 300, 600, 1200], list);
    }

    [Theory]
    [InlineData(250, 300)]
    [InlineData(5000, 1200)]
    [InlineData(10, 150)]
    public void Wia_nearest_value_from_list(int wanted, int expected) =>
        Assert.Equal(expected, WiaValueSet.List([150, 300, 600, 1200]).Nearest(wanted));

    [Fact]
    public void Wia_brightness_percent_maps_into_device_range()
    {
        var range = WiaValueSet.Range(-1000, 1000, 1);
        Assert.Equal(0, range.MapPercent(0));
        Assert.Equal(1000, range.MapPercent(100));
        Assert.Equal(-500, range.MapPercent(-50));
    }

    [Fact]
    public void Wia_errors_become_actionable_messages()
    {
        Assert.Contains("no paper", WiaErrors.ToUserMessage(WiaErrors.PaperEmpty, "Canon"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("switched on", WiaErrors.ToUserMessage(WiaErrors.Offline, "Canon"));
        Assert.Contains("0x80219999", WiaErrors.ToUserMessage(unchecked((int)0x80219999), "Canon"));
    }
}
