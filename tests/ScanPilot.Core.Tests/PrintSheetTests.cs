using ScanPilot.Core.Printing;
using ScanPilot.Imaging;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

public sealed class PrintSheetTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(35, 45, "4 × 6 in photo paper", 8)]   // the usual passport sheet
    [InlineData(25, 30, "4 × 6 in photo paper", 15)]  // stamp size
    [InlineData(50.8, 50.8, "4 × 6 in photo paper", 2)] // 2 × 2 in visa: 2 per sheet, like photo stores
    [InlineData(35, 45, "A4", 30)]
    public void Capacity_matches_what_photo_studios_print(double w, double h, string sheet, int expected) =>
        Assert.Equal(expected, SheetPlanner.Capacity(SheetSize.All.Single(s => s.Name == sheet), w, h));

    [Fact]
    public void Passport_4x6_turns_landscape_and_stays_inside_the_paper()
    {
        var layout = SheetPlanner.Plan(SheetSize.Photo4x6, 35, 45);

        Assert.True(layout.Landscape);
        Assert.Equal(8, layout.Count);
        Assert.All(layout.Positions, p =>
        {
            Assert.InRange(p.X, 0, layout.WidthMm - 35);
            Assert.InRange(p.Y, 0, layout.HeightMm - 45);
        });

        // No two photos overlap.
        for (var i = 0; i < layout.Count; i++)
        {
            for (var j = i + 1; j < layout.Count; j++)
            {
                var (a, b) = (layout.Positions[i], layout.Positions[j]);
                var apart = Math.Abs(a.X - b.X) >= 35 || Math.Abs(a.Y - b.Y) >= 45;
                Assert.True(apart, $"photos {i} and {j} overlap");
            }
        }
    }

    [Fact]
    public void Fewer_copies_are_centred()
    {
        var layout = SheetPlanner.Plan(SheetSize.Photo4x6, 35, 45, copies: 2);

        Assert.Equal(2, layout.Count);
        var left = layout.Positions.Min(p => p.X);
        var right = layout.WidthMm - (layout.Positions.Max(p => p.X) + 35);
        Assert.Equal(left, right, 3);
    }

    [Fact]
    public void Too_big_photo_is_rejected_with_a_clear_message()
    {
        var ex = Assert.Throws<ArgumentException>(() => SheetPlanner.Plan(SheetSize.Photo4x6, 200, 300));
        Assert.Contains("does not fit", ex.Message);
    }

    [Fact]
    public void Rendered_sheet_has_real_size_pixels_and_dpi()
    {
        var photoPath = Path.Combine(_temp.Root, "photo.png");
        using (var photo = new SKBitmap(new SKImageInfo(413, 531, SKColorType.Rgba8888, SKAlphaType.Opaque)))
        {
            photo.Erase(new SKColor(70, 120, 190));
            ImageOps.SavePng(photo, photoPath, 300);
        }

        var layout = SheetPlanner.Plan(SheetSize.Photo4x6, 35, 45);
        var output = Path.Combine(_temp.Root, "sheet.png");
        var (w, h) = PrintSheetRenderer.RenderToFile(photoPath, layout, output);

        Assert.Equal((1800, 1200), (w, h)); // 6 × 4 in at 300 dpi
        var bytes = File.ReadAllBytes(output);
        Assert.Equal(300, ImageDpi.ReadPng(bytes));

        using var sheet = SKBitmap.Decode(bytes);
        var (x, y) = layout.Positions[0];
        var centre = sheet.GetPixel((int)((x + 17.5) / 25.4 * 300), (int)((y + 22.5) / 25.4 * 300));
        Assert.Equal(new SKColor(70, 120, 190), centre); // a photo is where the layout says
        Assert.Equal(SKColors.White, sheet.GetPixel(2, 2)); // margins stay white
    }
}
