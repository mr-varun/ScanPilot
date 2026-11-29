using System.Runtime.CompilerServices;
using ScanPilot.Core.Scanning;
using SkiaSharp;

namespace ScanPilot.Drivers.Virtual;

/// <summary>Options for the fake device; tweak in tests to simulate slow or tilted scans.</summary>
public sealed record VirtualScannerOptions
{
    /// <summary>Pages delivered per side when scanning from the feeder.</summary>
    public int FeederPageCount { get; init; } = 3;

    public TimeSpan PageDelay { get; init; } = TimeSpan.FromMilliseconds(400);

    /// <summary>Rotates the printed content a little, to exercise deskew later.</summary>
    public float SkewDegrees { get; init; } = 1.5f;
}

/// <summary>
/// A scanner that does not need hardware. It renders realistic-looking pages so the whole
/// pipeline (UI, processing, OCR, export) can be developed and tested anywhere.
/// </summary>
public sealed class VirtualScannerDriver(VirtualScannerOptions? options = null) : IScannerDriver
{
    public const string DeviceId = "virtual:scanpilot";

    private readonly VirtualScannerOptions _options = options ?? new VirtualScannerOptions();

    public static ScannerInfo Device { get; } = new(
        DeviceId,
        "ScanPilot Virtual Scanner",
        ScannerKind.Virtual,
        new ScannerCapabilities(
            [75, 150, 200, 300, 600],
            [ColorMode.Color, ColorMode.Grayscale, ColorMode.BlackWhite],
            [PaperSource.Flatbed, PaperSource.Feeder, PaperSource.FeederDuplex]));

    public ScannerKind Kind => ScannerKind.Virtual;

    public Task<IReadOnlyList<ScannerInfo>> DiscoverAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ScannerInfo>>([Device]);

    public Task<ScannerCapabilities> GetCapabilitiesAsync(ScannerInfo scanner, CancellationToken cancellationToken = default) =>
        Task.FromResult(Device.Capabilities);

    public async IAsyncEnumerable<ScannedPage> ScanAsync(
        ScannerInfo scanner,
        ScanSettings settings,
        ScanSession session,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!Device.Capabilities.Resolutions.Contains(settings.Dpi))
        {
            throw new ScannerException($"The virtual scanner does not support {settings.Dpi} dpi.");
        }

        var sheets = settings.Source == PaperSource.Flatbed ? 1 : _options.FeederPageCount;
        var duplex = settings.Source == PaperSource.FeederDuplex;
        var index = 0;

        for (var sheet = 1; sheet <= sheets; sheet++)
        {
            foreach (var back in duplex ? new[] { false, true } : [false])
            {
                await Task.Delay(_options.PageDelay, cancellationToken).ConfigureAwait(false);
                index++;
                var path = session.NewPagePath(".png");
                var (w, h) = RenderPage(path, settings, index, sheet, back);
                yield return new ScannedPage(index, path, w, h, settings.Dpi, settings.ColorMode) { IsBackSide = back };
            }
        }
    }

    private (int Width, int Height) RenderPage(string path, ScanSettings settings, int index, int sheet, bool back)
    {
        var width = settings.PageSize.WidthPixels(settings.Dpi);
        var height = settings.PageSize.HeightPixels(settings.Dpi);
        var scale = settings.Dpi / 100f; // layout is designed at 100 dpi

        var colorType = settings.ColorMode == ColorMode.Color ? SKColorType.Rgba8888 : SKColorType.Gray8;
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, colorType, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(250, 249, 246)); // slightly off-white, like real paper
            canvas.RotateDegrees(_options.SkewDegrees, width / 2f, height / 2f);

            var accent = settings.ColorMode == ColorMode.Color ? new SKColor(0, 103, 192) : SKColors.Black;
            using var titleFont = new SKFont(SKTypeface.Default, 28 * scale);
            using var bodyFont = new SKFont(SKTypeface.Default, 12 * scale);
            using var accentPaint = new SKPaint { Color = accent, IsAntialias = true };
            using var textPaint = new SKPaint { Color = new SKColor(40, 40, 40), IsAntialias = true };
            using var linePaint = new SKPaint { Color = new SKColor(150, 150, 150), StrokeWidth = 1 * scale, IsAntialias = true };

            var margin = 60 * scale;
            canvas.DrawRect(margin, margin, width - (2 * margin), 6 * scale, accentPaint);
            canvas.DrawText("ScanPilot Virtual Scanner", margin, margin + (50 * scale), SKTextAlign.Left, titleFont, accentPaint);
            canvas.DrawText(
                $"Page {index} · sheet {sheet}{(back ? " (back)" : "")} · {settings.Dpi} dpi · {settings.ColorMode} · {settings.PageSize.Name}",
                margin,
                margin + (75 * scale),
                SKTextAlign.Left,
                bodyFont,
                textPaint);

            // Fake paragraphs of text.
            var y = margin + (120 * scale);
            var random = new Random(index);
            while (y < height - (margin * 2))
            {
                var lineWidth = (width - (2 * margin)) * (0.6f + (0.4f * (float)random.NextDouble()));
                canvas.DrawLine(margin, y, margin + lineWidth, y, linePaint);
                y += random.Next(0, 6) == 0 ? 36 * scale : 18 * scale;
            }
        }

        if (settings.ColorMode == ColorMode.BlackWhite)
        {
            Threshold(bitmap);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        data.SaveTo(file);
        return (width, height);
    }

    private static void Threshold(SKBitmap gray)
    {
        var span = gray.GetPixelSpan();
        var pixels = new byte[span.Length];
        span.CopyTo(pixels);
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = pixels[i] < 180 ? (byte)0 : (byte)255;
        }

        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, gray.GetPixels(), pixels.Length);
    }
}
