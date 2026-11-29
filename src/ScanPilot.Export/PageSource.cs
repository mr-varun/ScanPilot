using ScanPilot.Core.Scanning;
using ScanPilot.Imaging;
using SkiaSharp;

namespace ScanPilot.Export;

/// <summary>
/// Supplies scaled page bitmaps to the exporter. While the batch fits in a memory budget, the
/// latest scaled copy of each page is cached (so trying many JPEG qualities is fast); bigger
/// batches are decoded page by page so memory stays flat.
/// </summary>
internal sealed class PageSource : IDisposable
{
    internal const long DefaultMemoryBudgetBytes = 512L * 1024 * 1024;

    private readonly ExportRequest _request;
    private readonly ScaledPage?[] _cache;
    private readonly double[] _baseScale;
    private readonly bool _useCache;

    public PageSource(ExportRequest request, long memoryBudgetBytes = DefaultMemoryBudgetBytes)
    {
        _request = request;
        Pages = request.Pages;
        _cache = new ScaledPage?[Pages.Count];
        _baseScale = new double[Pages.Count];

        var maxDpi = request.Size.EffectiveMaxDpi;
        long estimated = 0;
        for (var i = 0; i < Pages.Count; i++)
        {
            var page = Pages[i];
            var (w, h) = ImageOps.ReadSize(page.SourcePath);
            _baseScale[i] = request.ExactPixelSize is null && maxDpi is { } cap && page.Dpi > cap ? (double)cap / page.Dpi : 1.0;
            var bytesPerPixel = page.ColorMode == ColorMode.Color ? 4 : 1;
            estimated += (long)(w * _baseScale[i] * h * _baseScale[i] * bytesPerPixel);
        }

        _useCache = estimated <= memoryBudgetBytes;
    }

    public IReadOnlyList<ExportPage> Pages { get; }

    public int Count => Pages.Count;

    public bool UsesCache => _useCache;

    /// <summary>Returns the page at <paramref name="factor"/> × its base scale. Always dispose the result.</summary>
    public ScaledPage Get(int index, double factor)
    {
        if (_cache[index] is { } cached && Math.Abs(cached.Factor - factor) < 1e-9)
        {
            return cached;
        }

        var page = Pages[index];
        using var original = page.ColorMode == ColorMode.Color ? ImageOps.Load(page.SourcePath) : ImageOps.LoadGray(page.SourcePath);

        SKBitmap bitmap;
        double effectiveScale;
        if (_request.ExactPixelSize is { } exact)
        {
            var w = Math.Max(1, (int)Math.Round(exact.Width * factor));
            var h = Math.Max(1, (int)Math.Round(exact.Height * factor));
            bitmap = ImageOps.Resize(original, w, h);
            effectiveScale = (double)w / original.Width;
        }
        else
        {
            effectiveScale = _baseScale[index] * factor;
            bitmap = ImageOps.Scale(original, effectiveScale);
        }

        if (page.ColorMode == ColorMode.BlackWhite && Math.Abs(effectiveScale - 1) > 0.001)
        {
            ImageOps.Threshold(bitmap); // resampling makes grays; snap back to pure B&W
        }

        var dpi = Math.Max(1, (int)Math.Round(page.Dpi * effectiveScale));
        if (!_useCache)
        {
            return new ScaledPage(bitmap, dpi, factor, owned: true);
        }

        _cache[index]?.Release();
        var result = new ScaledPage(bitmap, dpi, factor, owned: false);
        _cache[index] = result;
        return result;
    }

    public void Dispose()
    {
        foreach (var entry in _cache)
        {
            entry?.Release();
        }
    }
}

/// <summary>A scaled bitmap. Disposing only frees it when it is not held by the cache.</summary>
internal sealed class ScaledPage(SKBitmap bitmap, int dpi, double factor, bool owned) : IDisposable
{
    public SKBitmap Bitmap { get; } = bitmap;

    public int Dpi { get; } = dpi;

    public double Factor { get; } = factor;

    public void Dispose()
    {
        if (owned)
        {
            Bitmap.Dispose();
        }
    }

    internal void Release() => Bitmap.Dispose();
}
