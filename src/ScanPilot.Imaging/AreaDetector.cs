using ScanPilot.Core.Editing;
using SkiaSharp;

namespace ScanPilot.Imaging;

/// <summary>
/// Finds separate items lying on the scanner glass (photos, ID cards, signature slips) in a preview.
/// Works on a small copy: estimate the lid/background tone from the edges, mark pixels that differ,
/// grow them so nearby ink joins up, then take the bounding boxes of the connected blobs.
/// </summary>
public static class AreaDetector
{
    private const int WorkWidth = 360;

    public sealed record Options
    {
        /// <summary>How different from the background a pixel must be (0–255).</summary>
        public int Threshold { get; init; } = 28;

        /// <summary>Smallest item, as a fraction of the glass area.</summary>
        public double MinAreaFraction { get; init; } = 0.002;

        /// <summary>Joins marks closer than this fraction of the width (signature strokes).</summary>
        public double JoinFraction { get; init; } = 0.02;

        /// <summary>Extra border around each item, as a fraction of the width.</summary>
        public double MarginFraction { get; init; } = 0.01;
    }

    public static IReadOnlyList<CropRect> Detect(string imagePath, Options? options = null)
    {
        using var source = ImageOps.Load(imagePath);
        return Detect(source, options);
    }

    public static IReadOnlyList<CropRect> Detect(SKBitmap source, Options? options = null)
    {
        options ??= new Options();

        var scale = Math.Min(1.0, (double)WorkWidth / source.Width);
        using var small = ImageOps.Resize(source, Math.Max(8, (int)(source.Width * scale)), Math.Max(8, (int)(source.Height * scale)));
        using var gray = small.ColorType == SKColorType.Gray8 ? small.Copy() : ImageOps.ToGray(small);
        int w = gray.Width, h = gray.Height;
        var pixels = gray.GetPixelSpan().ToArray();
        var stride = gray.RowBytes;

        var background = EdgeMedian(pixels, w, h, stride);
        var mask = new bool[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                mask[(y * w) + x] = Math.Abs(pixels[(y * stride) + x] - background) > options.Threshold;
            }
        }

        var join = Math.Max(1, (int)Math.Round(w * options.JoinFraction));
        mask = Dilate(mask, w, h, join);

        var minPixels = options.MinAreaFraction * w * h;
        var margin = (int)Math.Round(w * options.MarginFraction);
        var boxes = new List<CropRect>();
        foreach (var (x0, y0, x1, y1) in Components(mask, w, h))
        {
            var bw = x1 - x0 + 1;
            var bh = y1 - y0 + 1;
            if (bw * bh < minPixels || (bw >= w * 0.97 && bh >= h * 0.97))
            {
                continue; // dust, or the whole glass (nothing to separate)
            }

            // Dilation grew the blob by `join`; shrink back, then add a small margin.
            var grow = margin - join;
            var left = Math.Clamp(x0 - grow, 0, w - 1);
            var top = Math.Clamp(y0 - grow, 0, h - 1);
            var right = Math.Clamp(x1 + grow, left, w - 1);
            var bottom = Math.Clamp(y1 + grow, top, h - 1);
            boxes.Add(new CropRect((double)left / w, (double)top / h, (double)(right - left + 1) / w, (double)(bottom - top + 1) / h));
        }

        // Reading order: top to bottom, then left to right.
        return boxes.OrderBy(b => Math.Round(b.Y * 10)).ThenBy(b => b.X).ToList();
    }

    private static int EdgeMedian(byte[] pixels, int w, int h, int stride)
    {
        var samples = new List<byte>((2 * w) + (2 * h));
        for (var x = 0; x < w; x++)
        {
            samples.Add(pixels[x]);
            samples.Add(pixels[((h - 1) * stride) + x]);
        }

        for (var y = 0; y < h; y++)
        {
            samples.Add(pixels[y * stride]);
            samples.Add(pixels[(y * stride) + w - 1]);
        }

        samples.Sort();
        return samples[samples.Count / 2];
    }

    /// <summary>Square dilation done as two separable passes (fast even for big radii).</summary>
    private static bool[] Dilate(bool[] mask, int w, int h, int radius)
    {
        var horizontal = new bool[mask.Length];
        for (var y = 0; y < h; y++)
        {
            var last = int.MinValue / 2;
            for (var x = 0; x < w; x++)
            {
                if (mask[(y * w) + x])
                {
                    last = x;
                }

                if (x - last <= radius)
                {
                    horizontal[(y * w) + x] = true;
                }
            }

            last = int.MaxValue / 2;
            for (var x = w - 1; x >= 0; x--)
            {
                if (mask[(y * w) + x])
                {
                    last = x;
                }

                if (last - x <= radius)
                {
                    horizontal[(y * w) + x] = true;
                }
            }
        }

        var result = new bool[mask.Length];
        for (var x = 0; x < w; x++)
        {
            var last = int.MinValue / 2;
            for (var y = 0; y < h; y++)
            {
                if (horizontal[(y * w) + x])
                {
                    last = y;
                }

                if (y - last <= radius)
                {
                    result[(y * w) + x] = true;
                }
            }

            last = int.MaxValue / 2;
            for (var y = h - 1; y >= 0; y--)
            {
                if (horizontal[(y * w) + x])
                {
                    last = y;
                }

                if (last - y <= radius)
                {
                    result[(y * w) + x] = true;
                }
            }
        }

        return result;
    }

    private static IEnumerable<(int X0, int Y0, int X1, int Y1)> Components(bool[] mask, int w, int h)
    {
        var seen = new bool[mask.Length];
        var stack = new Stack<int>();
        for (var start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || seen[start])
            {
                continue;
            }

            int x0 = w, y0 = h, x1 = 0, y1 = 0;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                int x = i % w, y = i / w;
                x0 = Math.Min(x0, x);
                y0 = Math.Min(y0, y);
                x1 = Math.Max(x1, x);
                y1 = Math.Max(y1, y);

                if (x > 0)
                {
                    Visit(i - 1);
                }

                if (x < w - 1)
                {
                    Visit(i + 1);
                }

                if (y > 0)
                {
                    Visit(i - w);
                }

                if (y < h - 1)
                {
                    Visit(i + w);
                }
            }

            yield return (x0, y0, x1, y1);
        }

        void Visit(int i)
        {
            if (mask[i] && !seen[i])
            {
                seen[i] = true;
                stack.Push(i);
            }
        }
    }
}
