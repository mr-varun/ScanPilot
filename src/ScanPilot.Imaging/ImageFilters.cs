using SkiaSharp;

namespace ScanPilot.Imaging;

public enum FilterMode
{
    Original,
    Grayscale,
    BlackWhite,
}

/// <summary>Photo/document adjustments. All zero = no change.</summary>
public sealed record Adjustments
{
    /// <summary>-100..100.</summary>
    public int Brightness { get; init; }

    /// <summary>-100..100.</summary>
    public int Contrast { get; init; }

    /// <summary>-100 (gray) .. 100 (vivid).</summary>
    public int Saturation { get; init; }

    /// <summary>0..100.</summary>
    public int Sharpen { get; init; }

    public FilterMode Mode { get; init; }

    /// <summary>Make paper pure white and text darker (levels from the page's own histogram).</summary>
    public bool WhitenBackground { get; init; }

    public bool IsIdentity => Brightness == 0 && Contrast == 0 && Saturation == 0 && Sharpen == 0 && Mode == FilterMode.Original && !WhitenBackground;

    public static Adjustments None { get; } = new();
}

/// <summary>Fast adjustments with Skia color filters (no per-pixel managed loops except histograms).</summary>
public static class ImageFilters
{
    public static SKBitmap Apply(SKBitmap source, Adjustments a)
    {
        var gray = source.ColorType == SKColorType.Gray8 || a.Mode != FilterMode.Original;
        var result = new SKBitmap(new SKImageInfo(source.Width, source.Height, gray ? SKColorType.Gray8 : SKColorType.Rgba8888, SKAlphaType.Opaque));

        using (var image = SKImage.FromBitmap(source))
        using (var canvas = new SKCanvas(result))
        using (var paint = new SKPaint())
        {
            canvas.Clear(SKColors.White);
            paint.ColorFilter = BuildColorFilter(source, a);
            if (a.Sharpen > 0)
            {
                paint.ImageFilter = SharpenFilter(a.Sharpen);
            }

            canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default, paint);
        }

        if (a.Mode == FilterMode.BlackWhite)
        {
            ImageOps.Threshold(result, (byte)OtsuThreshold(Histogram(result)));
        }

        return result;
    }

    /// <summary>One-click "make it look good": stretch levels, whiten paper, a little sharpening.</summary>
    public static Adjustments Auto(SKBitmap source) => new()
    {
        WhitenBackground = true,
        Sharpen = 20,
        Saturation = source.ColorType == SKColorType.Gray8 ? 0 : 10,
    };

    private static SKColorFilter? BuildColorFilter(SKBitmap source, Adjustments a)
    {
        var filters = new List<SKColorFilter>();

        if (a.WhitenBackground)
        {
            var (black, white) = PaperLevels(source);
            filters.Add(SKColorFilter.CreateTable(LevelsTable(black, white)));
        }

        if (a.Brightness != 0 || a.Contrast != 0)
        {
            // contrast scales around mid-gray, brightness shifts.
            var c = 1f + (a.Contrast / 100f * (a.Contrast > 0 ? 1.5f : 0.9f));
            var b = a.Brightness / 100f * 0.5f;
            var t = ((1f - c) / 2f) + b;
            filters.Add(SKColorFilter.CreateColorMatrix(
            [
                c, 0, 0, 0, t,
                0, c, 0, 0, t,
                0, 0, c, 0, t,
                0, 0, 0, 1, 0,
            ]));
        }

        var saturation = a.Mode == FilterMode.Original ? 1f + (a.Saturation / 100f) : 0f;
        if (Math.Abs(saturation - 1f) > 0.001f)
        {
            filters.Add(SKColorFilter.CreateColorMatrix(SaturationMatrix(saturation)));
        }

        if (filters.Count == 0)
        {
            return null;
        }

        var combined = filters[0];
        for (var i = 1; i < filters.Count; i++)
        {
            combined = SKColorFilter.CreateCompose(filters[i], combined);
        }

        return combined;
    }

    private static float[] SaturationMatrix(float s)
    {
        const float r = 0.2126f, g = 0.7152f, b = 0.0722f;
        return
        [
            r + ((1 - r) * s), g - (g * s), b - (b * s), 0, 0,
            r - (r * s), g + ((1 - g) * s), b - (b * s), 0, 0,
            r - (r * s), g - (g * s), b + ((1 - b) * s), 0, 0,
            0, 0, 0, 1, 0,
        ];
    }

    private static SKImageFilter SharpenFilter(int amount)
    {
        var k = amount / 100f * 1.2f;
        return SKImageFilter.CreateMatrixConvolution(
            new SKSizeI(3, 3),
            [0, -k, 0, -k, 1 + (4 * k), -k, 0, -k, 0],
            1f,
            0f,
            new SKPointI(1, 1),
            SKShaderTileMode.Clamp,
            false);
    }

    /// <summary>Black and white points for documents: paper (bright peak) becomes 255, darkest ink 0.</summary>
    internal static (int Black, int White) PaperLevels(SKBitmap source)
    {
        var histogram = Histogram(source);
        var total = histogram.Sum();
        var black = Percentile(histogram, total, 0.01);
        var white = Percentile(histogram, total, 0.90); // most of a page is paper
        if (white - black < 40)
        {
            return (0, 255); // photo-like or blank: leave alone
        }

        return (black, Math.Max(black + 30, white - 8));
    }

    internal static byte[] LevelsTable(int black, int white)
    {
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var v = (i - black) * 255.0 / Math.Max(1, white - black);
            table[i] = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
        }

        return table;
    }

    /// <summary>Luminance histogram of a downscaled copy (fast and good enough for levels).</summary>
    public static int[] Histogram(SKBitmap source)
    {
        var scale = Math.Min(1.0, 600.0 / Math.Max(source.Width, source.Height));
        using var small = scale < 1 ? ImageOps.Resize(source, (int)(source.Width * scale), (int)(source.Height * scale)) : source.Copy();
        using var gray = small.ColorType == SKColorType.Gray8 ? small.Copy() : ImageOps.ToGray(small);
        var histogram = new int[256];
        var span = gray.GetPixelSpan();
        for (var y = 0; y < gray.Height; y++)
        {
            var row = span.Slice(y * gray.RowBytes, gray.Width);
            foreach (var v in row)
            {
                histogram[v]++;
            }
        }

        return histogram;
    }

    /// <summary>Otsu's method: the threshold that best separates ink from paper.</summary>
    public static int OtsuThreshold(int[] histogram)
    {
        long total = histogram.Sum();
        if (total == 0)
        {
            return 128;
        }

        double sum = 0;
        for (var i = 0; i < 256; i++)
        {
            sum += i * (double)histogram[i];
        }

        double sumBack = 0, bestVariance = -1;
        long weightBack = 0;
        var best = 128;
        for (var t = 0; t < 256; t++)
        {
            weightBack += histogram[t];
            if (weightBack == 0)
            {
                continue;
            }

            var weightFore = total - weightBack;
            if (weightFore == 0)
            {
                break;
            }

            sumBack += t * (double)histogram[t];
            var meanBack = sumBack / weightBack;
            var meanFore = (sum - sumBack) / weightFore;
            var variance = (double)weightBack * weightFore * (meanBack - meanFore) * (meanBack - meanFore);
            if (variance > bestVariance)
            {
                bestVariance = variance;
                best = t;
            }
        }

        return Math.Clamp(best + 1, 1, 254);
    }

    private static int Percentile(int[] histogram, long total, double fraction)
    {
        var target = total * fraction;
        long running = 0;
        for (var i = 0; i < 256; i++)
        {
            running += histogram[i];
            if (running >= target)
            {
                return i;
            }
        }

        return 255;
    }
}
