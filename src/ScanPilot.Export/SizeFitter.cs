using ScanPilot.Core.Presets;

namespace ScanPilot.Export;

/// <summary>
/// Finds the best-looking output that fits a byte budget: highest JPEG quality first, and only
/// when quality would get ugly, a smaller pixel size.
/// </summary>
internal static class SizeFitter
{
    internal const int MaxQuality = 92;
    internal const int GoodQualityFloor = 45;
    internal const int LastResortQuality = 15;

    /// <summary>Scale factors tried in order (relative to the base scale).</summary>
    internal static readonly double[] ScaleSteps = [1.0, 0.85, 0.7, 0.55, 0.42, 0.32, 0.25, 0.18, 0.12];

    internal readonly record struct Fit(byte[] Bytes, int Quality, double Scale, bool Fits);

    /// <param name="render">Produces the output bytes for (quality, scale factor).</param>
    /// <param name="usesQuality">False for lossless output (PNG): only the scale can change.</param>
    public static Fit Run(FileSizeRule rule, Func<int, double, byte[]> render, bool usesQuality)
    {
        if (rule.Mode != SizeMode.TargetSize || rule.MaxBytes is not { } max)
        {
            var q = rule.JpegQuality;
            return new Fit(render(q, 1.0), q, 1.0, true);
        }

        var steps = rule.KeepPixelSize ? [1.0] : ScaleSteps;

        if (!usesQuality)
        {
            byte[]? last = null;
            foreach (var scale in steps)
            {
                last = render(100, scale);
                if (last.Length <= max)
                {
                    return new Fit(last, 100, scale, true);
                }
            }

            return new Fit(last!, 100, steps[^1], false);
        }

        // Pass 1: keep quality decent, shrink pixels if needed. Pass 2: allow low quality.
        int[] floors = rule.KeepPixelSize ? [LastResortQuality] : [GoodQualityFloor, LastResortQuality];
        Fit? smallest = null;
        foreach (var floor in floors)
        {
            foreach (var scale in steps)
            {
                var atFloor = render(floor, scale);
                if (atFloor.Length > max)
                {
                    if (smallest is null || atFloor.Length < smallest.Value.Bytes.Length)
                    {
                        smallest = new Fit(atFloor, floor, scale, false);
                    }

                    continue;
                }

                // Binary search the highest quality that still fits.
                int lo = floor, hi = MaxQuality;
                var best = atFloor;
                while (lo < hi)
                {
                    var mid = (lo + hi + 1) / 2;
                    var bytes = render(mid, scale);
                    if (bytes.Length <= max)
                    {
                        best = bytes;
                        lo = mid;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }

                return new Fit(best, lo, scale, true);
            }
        }

        return smallest!.Value;
    }
}
