using ScanPilot.Core.Editing;
using SkiaSharp;

namespace ScanPilot.Imaging;

/// <summary>Basic, lossless-where-possible image operations used by the editor and exporter.</summary>
public static class ImageOps
{
    public static SKBitmap Load(string path) =>
        SKBitmap.Decode(path) ?? throw new InvalidDataException($"The image '{Path.GetFileName(path)}' could not be read.");

    /// <summary>Loads and converts to 8-bit gray (smaller, and what gray/B&amp;W scans should be).</summary>
    public static SKBitmap LoadGray(string path)
    {
        using var source = Load(path);
        return source.ColorType == SKColorType.Gray8 ? source.Copy() : ToGray(source);
    }

    public static (int Width, int Height) ReadSize(string path)
    {
        using var codec = SKCodec.Create(path) ?? throw new InvalidDataException($"The image '{Path.GetFileName(path)}' could not be read.");
        return (codec.Info.Width, codec.Info.Height);
    }

    public static SKBitmap ToGray(SKBitmap source)
    {
        var gray = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Gray8, SKAlphaType.Opaque));
        using var image = SKImage.FromBitmap(source);
        using var canvas = new SKCanvas(gray);
        canvas.Clear(SKColors.White);
        canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);
        return gray;
    }

    public static SKBitmap Crop(SKBitmap source, CropRect crop)
    {
        var (x, y, w, h) = crop.ToPixels(source.Width, source.Height);
        var result = new SKBitmap(new SKImageInfo(w, h, source.ColorType, SKAlphaType.Opaque));
        using var image = SKImage.FromBitmap(source);
        using var canvas = new SKCanvas(result);
        canvas.DrawImage(image, new SKRect(x, y, x + w, y + h), new SKRect(0, 0, w, h), SKSamplingOptions.Default);
        return result;
    }

    /// <summary>Rotates clockwise by a multiple of 90°.</summary>
    public static SKBitmap Rotate(SKBitmap source, int degreesClockwise)
    {
        var degrees = ((degreesClockwise % 360) + 360) % 360;
        if (degrees % 90 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(degreesClockwise), "Only multiples of 90° are supported.");
        }

        var swap = degrees is 90 or 270;
        var (w, h) = swap ? (source.Height, source.Width) : (source.Width, source.Height);
        var result = new SKBitmap(new SKImageInfo(w, h, source.ColorType, SKAlphaType.Opaque));
        using var image = SKImage.FromBitmap(source);
        using var canvas = new SKCanvas(result);
        canvas.Translate(w / 2f, h / 2f);
        canvas.RotateDegrees(degrees);
        canvas.Translate(-source.Width / 2f, -source.Height / 2f);
        canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);
        return result;
    }

    public static SKBitmap Resize(SKBitmap source, int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == source.Width && height == source.Height)
        {
            return source.Copy();
        }

        // Strong downscales need mipmaps to avoid aliasing; mild ones look best with a cubic filter.
        var shrink = Math.Min((double)width / source.Width, (double)height / source.Height);
        var sampling = shrink < 0.5
            ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)
            : new SKSamplingOptions(SKCubicResampler.Mitchell);

        using var image = SKImage.FromBitmap(source);
        var result = new SKBitmap(new SKImageInfo(width, height, source.ColorType, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(result);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(image, new SKRect(0, 0, width, height), sampling, paint);
        return result;
    }

    public static SKBitmap Scale(SKBitmap source, double scale) =>
        scale >= 0.999
            ? source.Copy()
            : Resize(source, (int)Math.Round(source.Width * scale), (int)Math.Round(source.Height * scale));

    /// <summary>Converts a gray image to pure black and white in place.</summary>
    public static void Threshold(SKBitmap gray, byte level = 160)
    {
        if (gray.ColorType != SKColorType.Gray8)
        {
            throw new ArgumentException("Threshold needs an 8-bit gray image.", nameof(gray));
        }

        var pixels = gray.GetPixelSpan().ToArray();
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = pixels[i] < level ? (byte)0 : (byte)255;
        }

        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, gray.GetPixels(), pixels.Length);
    }

    public static byte[] EncodeJpeg(SKBitmap bitmap, int quality, int dpi)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 1, 100));
        return ImageDpi.SetJpeg(data.ToArray(), dpi);
    }

    public static byte[] EncodePng(SKBitmap bitmap, int dpi)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return ImageDpi.SetPng(data.ToArray(), dpi);
    }

    public static void SavePng(SKBitmap bitmap, string path, int dpi) => File.WriteAllBytes(path, EncodePng(bitmap, dpi));

    /// <summary>
    /// Converts a raw scan (usually a big BMP from WIA/TWAIN) into the session's PNG format: gray when
    /// gray was asked for, pure B&amp;W for black-and-white. Deletes the source file.
    /// </summary>
    public static (int Width, int Height) ImportScan(string sourcePath, string pngPath, ScanPilot.Core.Scanning.ColorMode mode, int dpi)
    {
        try
        {
            using var bitmap = mode == ScanPilot.Core.Scanning.ColorMode.Color ? Load(sourcePath) : LoadGray(sourcePath);
            if (mode == ScanPilot.Core.Scanning.ColorMode.BlackWhite)
            {
                Threshold(bitmap);
            }

            SavePng(bitmap, pngPath, dpi);
            return (bitmap.Width, bitmap.Height);
        }
        finally
        {
            File.Delete(sourcePath);
        }
    }
}
