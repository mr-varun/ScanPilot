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

    /// <summary>What lies on the glass for flatbed scans.</summary>
    public VirtualScene FlatbedScene { get; init; } = VirtualScene.Document;

    /// <summary>Reads SCANPILOT_VIRTUAL_SCENE=photo-signature (handy for trying multi-area scanning).</summary>
    public static VirtualScannerOptions FromEnvironment() => new()
    {
        FlatbedScene = Environment.GetEnvironmentVariable("SCANPILOT_VIRTUAL_SCENE") == "photo-signature"
            ? VirtualScene.PhotoAndSignature
            : VirtualScene.Document,
    };
}

public enum VirtualScene
{
    /// <summary>A full text page.</summary>
    Document,

    /// <summary>A passport photo and a signature slip lying on an empty glass.</summary>
    PhotoAndSignature,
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
                var (w, h) = settings.Source == PaperSource.Flatbed && _options.FlatbedScene == VirtualScene.PhotoAndSignature
                    ? RenderPhotoAndSignature(path, settings)
                    : RenderPage(path, settings, index, sheet, back);
                yield return new ScannedPage(index, path, w, h, settings.Dpi, settings.ColorMode) { IsBackSide = back };
            }
        }
    }

    /// <summary>Where the items lie on the glass (normalized), so tests can check detection.</summary>
    public static (float X, float Y, float W, float H) PhotoBounds(PageSize page) =>
        (0.12f, 0.08f, 35f / (float)page.WidthMm, 45f / (float)page.HeightMm);

    public static (float X, float Y, float W, float H) SignatureBounds(PageSize page) =>
        (0.45f, 0.55f, 60f / (float)page.WidthMm, 22f / (float)page.HeightMm);

    /// <summary>The inked part of the signature slip (the white paper itself is invisible on a white lid).</summary>
    public static (float X, float Y, float W, float H) SignatureInkBounds(PageSize page)
    {
        var (x, y, w, h) = SignatureBounds(page);
        return (x + (0.1f * w), y + (0.25f * h), 0.8f * w, 0.55f * h);
    }

    private static (int Width, int Height) RenderPhotoAndSignature(string path, ScanSettings settings)
    {
        var width = settings.PageSize.WidthPixels(settings.Dpi);
        var height = settings.PageSize.HeightPixels(settings.Dpi);
        var colorType = settings.ColorMode == ColorMode.Color ? SKColorType.Rgba8888 : SKColorType.Gray8;
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, colorType, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(252, 252, 250)); // white scanner lid

            // Passport photo: blue backdrop, a face and shoulders.
            var (px, py, pw, ph) = PhotoBounds(settings.PageSize);
            var photo = new SKRect(px * width, py * height, (px + pw) * width, (py + ph) * height);
            using (var backdrop = new SKPaint { Color = new SKColor(70, 120, 190), IsAntialias = true })
            {
                canvas.DrawRect(photo, backdrop);
            }

            using (var skin = new SKPaint { Color = new SKColor(225, 180, 150), IsAntialias = true })
            using (var shirt = new SKPaint { Color = new SKColor(40, 40, 50), IsAntialias = true })
            {
                canvas.DrawOval(photo.MidX, photo.Top + (photo.Height * 0.4f), photo.Width * 0.22f, photo.Height * 0.2f, skin);
                canvas.DrawRect(photo.Left + (photo.Width * 0.15f), photo.Top + (photo.Height * 0.7f), photo.Width * 0.7f, photo.Height * 0.3f, shirt);
            }

            // Signature slip: white paper (invisible against the lid) with blue ink.
            var (sx, sy, sw, sh) = SignatureBounds(settings.PageSize);
            var slip = new SKRect(sx * width, sy * height, (sx + sw) * width, (sy + sh) * height);
            using var ink = new SKPaint { Color = new SKColor(20, 40, 140), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(2, width / 400f), StrokeCap = SKStrokeCap.Round };
            // A wavy scribble from 10 % to 90 % of the slip width, ±25 % of its height.
            const int segments = 120;
            for (var i = 0; i < segments; i++)
            {
                float X(int k) => slip.Left + (slip.Width * (0.1f + (0.8f * k / segments)));
                float Y(int k) => slip.MidY - (slip.Height * 0.25f * MathF.Sin(k / (float)segments * 12 * MathF.PI));
                canvas.DrawLine(X(i), Y(i), X(i + 1), Y(i + 1), ink);
            }

            canvas.DrawLine(slip.Left + (slip.Width * 0.1f), slip.Bottom - (slip.Height * 0.2f), slip.Right - (slip.Width * 0.1f), slip.Bottom - (slip.Height * 0.2f), ink);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        data.SaveTo(file);
        return (width, height);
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
