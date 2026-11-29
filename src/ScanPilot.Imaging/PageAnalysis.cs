using ScanPilot.Core.Editing;
using SkiaSharp;

namespace ScanPilot.Imaging;

/// <summary>Automatic fixes: straighten tilted scans, crop to the item, spot blank pages.</summary>
public static class PageAnalysis
{
    /// <summary>
    /// Estimates how many degrees the content is tilted (positive = clockwise) by finding the angle at
    /// which dark pixels line up into the sharpest rows (projection profile). Range ±<paramref name="maxDegrees"/>.
    /// </summary>
    public static double EstimateSkew(SKBitmap source, double maxDegrees = 6)
    {
        var points = DarkPoints(source, 1000, out var height);
        if (points.Count < 50)
        {
            return 0;
        }

        double Score(double degrees)
        {
            var rad = degrees * Math.PI / 180;
            double sin = Math.Sin(rad), cos = Math.Cos(rad);
            var bins = new int[(int)(height * 1.6) + 2];
            var offset = height * 0.3;
            foreach (var (x, y) in points)
            {
                var row = (int)((y * cos) - (x * sin) + offset);
                if ((uint)row < (uint)bins.Length)
                {
                    bins[row]++;
                }
            }

            double s = 0;
            foreach (var b in bins)
            {
                s += (double)b * b;
            }

            return s;
        }

        double best = 0, bestScore = Score(0);
        for (var a = -maxDegrees; a <= maxDegrees + 1e-9; a += 0.25)
        {
            var s = Score(a);
            if (s > bestScore)
            {
                (best, bestScore) = (a, s);
            }
        }

        // Refine around the best coarse angle.
        for (var a = best - 0.25; a <= best + 0.25 + 1e-9; a += 0.05)
        {
            var s = Score(a);
            if (s > bestScore)
            {
                (best, bestScore) = (a, s);
            }
        }

        return Math.Abs(best) < 0.1 ? 0 : Math.Round(best, 2);
    }

    /// <summary>Rotates by any angle around the centre, keeping the size and filling corners with white.</summary>
    public static SKBitmap RotateArbitrary(SKBitmap source, double degreesClockwise)
    {
        var result = new SKBitmap(new SKImageInfo(source.Width, source.Height, source.ColorType, SKAlphaType.Opaque));
        using var image = SKImage.FromBitmap(source);
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.White);
        canvas.Translate(source.Width / 2f, source.Height / 2f);
        canvas.RotateDegrees((float)degreesClockwise);
        canvas.Translate(-source.Width / 2f, -source.Height / 2f);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKCubicResampler.Mitchell));
        return result;
    }

    /// <summary>Straightens the page. Returns null when it is already straight.</summary>
    public static SKBitmap? Straighten(SKBitmap source)
    {
        var skew = EstimateSkew(source);
        return skew == 0 ? null : RotateArbitrary(source, -skew);
    }

    /// <summary>The main item on the page (largest detected area), or null when it fills the page.</summary>
    public static CropRect? FindContent(SKBitmap source)
    {
        var areas = AreaDetector.Detect(source);
        if (areas.Count == 0)
        {
            return null;
        }

        // Union of all items, so a document with separated blocks is not cut down to one block.
        var left = areas.Min(a => a.X);
        var top = areas.Min(a => a.Y);
        var right = areas.Max(a => a.X + a.Width);
        var bottom = areas.Max(a => a.Y + a.Height);
        var crop = new CropRect(left, top, right - left, bottom - top).Clamp();
        return crop.Width * crop.Height > 0.97 ? null : crop;
    }

    /// <summary>True when the page has (almost) nothing on it. Edges are ignored (shadows, lid gaps).</summary>
    public static bool IsBlank(SKBitmap source, double maxInkFraction = 0.0015)
    {
        var scale = Math.Min(1.0, 500.0 / Math.Max(source.Width, source.Height));
        using var small = ImageOps.Resize(source, Math.Max(8, (int)(source.Width * scale)), Math.Max(8, (int)(source.Height * scale)));
        using var gray = small.ColorType == SKColorType.Gray8 ? small.Copy() : ImageOps.ToGray(small);
        var span = gray.GetPixelSpan();
        int w = gray.Width, h = gray.Height;
        int x0 = w / 20, x1 = w - (w / 20), y0 = h / 20, y1 = h - (h / 20);

        var values = new List<byte>((x1 - x0) * (y1 - y0));
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                values.Add(span[(y * gray.RowBytes) + x]);
            }
        }

        if (values.Count == 0)
        {
            return true;
        }

        values.Sort();
        var paper = values[values.Count / 2];
        var ink = values.Count(v => v < paper - 60);
        return ink < values.Count * maxInkFraction;
    }

    private static List<(float X, float Y)> DarkPoints(SKBitmap source, int workWidth, out int height)
    {
        var scale = Math.Min(1.0, (double)workWidth / source.Width);
        using var small = ImageOps.Resize(source, Math.Max(8, (int)(source.Width * scale)), Math.Max(8, (int)(source.Height * scale)));
        using var gray = small.ColorType == SKColorType.Gray8 ? small.Copy() : ImageOps.ToGray(small);
        var threshold = ImageFilters.OtsuThreshold(ImageFilters.Histogram(gray));
        var span = gray.GetPixelSpan();
        var points = new List<(float, float)>();
        for (var y = 0; y < gray.Height; y++)
        {
            for (var x = 0; x < gray.Width; x++)
            {
                if (span[(y * gray.RowBytes) + x] < threshold)
                {
                    points.Add((x, y));
                }
            }
        }

        height = gray.Height;

        // Mostly-dark images (photos) have no text lines to align; sample to keep it fast.
        if (points.Count > 200_000)
        {
            var step = points.Count / 200_000 + 1;
            points = points.Where((_, i) => i % step == 0).ToList();
        }

        return points;
    }
}
