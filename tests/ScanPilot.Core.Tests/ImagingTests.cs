using ScanPilot.Core.Editing;
using ScanPilot.Imaging;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

public sealed class ImagingTests
{
    [Fact]
    public void Crop_uses_normalized_rectangle()
    {
        using var source = Solid(400, 200, SKColors.White);

        using var cropped = ImageOps.Crop(source, new CropRect(0.25, 0.5, 0.5, 0.5));

        Assert.Equal(200, cropped.Width);
        Assert.Equal(100, cropped.Height);
    }

    [Fact]
    public void Crop_rect_is_clamped_inside_the_image()
    {
        var (x, y, w, h) = new CropRect(0.9, -0.2, 0.5, 2).ToPixels(100, 100);

        Assert.Equal((90, 0, 10, 100), (x, y, w, h));
        Assert.True(CropRect.Full.IsFull);
        Assert.False(new CropRect(0.1, 0, 0.9, 1).IsFull);
    }

    [Theory]
    [InlineData(90, 299, 0)]    // top-left marker ends up top-right
    [InlineData(180, 199, 299)] // bottom-right
    [InlineData(270, 0, 199)]   // bottom-left
    public void Rotate_moves_pixels_clockwise(int degrees, int expectX, int expectY)
    {
        using var source = Solid(200, 300, SKColors.White);
        source.SetPixel(0, 0, SKColors.Red);
        source.SetPixel(1, 0, SKColors.Red);
        source.SetPixel(0, 1, SKColors.Red);
        source.SetPixel(1, 1, SKColors.Red);

        using var rotated = ImageOps.Rotate(source, degrees);

        var swapped = degrees % 180 != 0;
        Assert.Equal(swapped ? 300 : 200, rotated.Width);
        Assert.Equal(swapped ? 200 : 300, rotated.Height);
        Assert.True(rotated.GetPixel(expectX, expectY).Red > 200 && rotated.GetPixel(expectX, expectY).Green < 80);
    }

    [Fact]
    public void Resize_produces_exact_pixel_size()
    {
        using var source = Solid(1000, 1300, SKColors.Gray);

        using var resized = ImageOps.Resize(source, 200, 230);

        Assert.Equal((200, 230), (resized.Width, resized.Height));
    }

    [Fact]
    public void Threshold_leaves_only_black_and_white()
    {
        using var color = Solid(10, 10, new SKColor(100, 100, 100));
        using var gray = ImageOps.ToGray(color);
        gray.SetPixel(0, 0, new SKColor(220, 220, 220));

        ImageOps.Threshold(gray);

        Assert.Equal(new byte[] { 0, 255 }, gray.Pixels.Select(p => p.Red).Distinct().Order().ToArray());
    }

    [Fact]
    public void Jpeg_carries_requested_dpi()
    {
        using var bitmap = Solid(50, 50, SKColors.CornflowerBlue);

        var jpeg = ImageOps.EncodeJpeg(bitmap, 80, 300);

        Assert.Equal(300, ImageDpi.ReadJpeg(jpeg));
        using var decoded = SKBitmap.Decode(jpeg);
        Assert.Equal(50, decoded.Width);
    }

    [Fact]
    public void Jpeg_without_jfif_header_gets_one()
    {
        byte[] bare = [0xFF, 0xD8, 0xFF, 0xDB, 0x00, 0x02, 0xFF, 0xD9];

        var patched = ImageDpi.SetJpeg(bare, 200);

        Assert.Equal(200, ImageDpi.ReadJpeg(patched));
        Assert.Equal(bare.Length + 18, patched.Length);
    }

    [Fact]
    public void Png_carries_requested_dpi_and_still_decodes()
    {
        using var bitmap = Solid(40, 30, SKColors.Orange);

        var png = ImageOps.EncodePng(bitmap, 300);

        Assert.Equal(300, ImageDpi.ReadPng(png));
        using var decoded = SKBitmap.Decode(png);
        Assert.Equal((40, 30), (decoded.Width, decoded.Height));
    }

    [Fact]
    public void Passport_aspect_ratio_is_width_over_height()
    {
        var passport = CropAspect.All.Single(a => a.Name.StartsWith("Passport", StringComparison.Ordinal));
        Assert.Equal(35.0 / 45.0, passport.Ratio!.Value, 6);
        Assert.Null(CropAspect.Free.Ratio);
    }

    private static SKBitmap Solid(int w, int h, SKColor color)
    {
        var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
        bitmap.Erase(color);
        return bitmap;
    }
}
