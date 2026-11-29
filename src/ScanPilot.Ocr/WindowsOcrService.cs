using Microsoft.Extensions.Logging;
using ScanPilot.Core.Ocr;
using OcrLine = ScanPilot.Core.Ocr.OcrLine;
using OcrResult = ScanPilot.Core.Ocr.OcrResult;
using OcrWord = ScanPilot.Core.Ocr.OcrWord;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ScanPilot.Ocr;

/// <summary>
/// Text recognition with Windows' own OCR engine, using the languages installed in Windows
/// (Settings → Time &amp; language → Language). Nothing to download or pay for.
/// </summary>
public sealed class WindowsOcrService : IOcrService
{
    private readonly ILogger<WindowsOcrService> _logger;
    private readonly OcrEngine? _engine;

    public WindowsOcrService(ILogger<WindowsOcrService> logger)
    {
        _logger = logger;
        try
        {
            _engine = OcrEngine.TryCreateFromUserProfileLanguages()
                ?? OcrEngine.AvailableRecognizerLanguages.Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault(e => e is not null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Windows OCR is not available");
        }
    }

    public bool IsAvailable => _engine is not null;

    public string? LanguageName => _engine?.RecognizerLanguage.DisplayName;

    public async Task<OcrResult> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        if (_engine is null)
        {
            return OcrResult.Empty;
        }

        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(imagePath)).AsTask(cancellationToken).ConfigureAwait(false);
        using IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read).AsTask(cancellationToken).ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);

        // The engine has a size limit; shrink big scans and map the boxes back afterwards.
        var width = (int)decoder.PixelWidth;
        var height = (int)decoder.PixelHeight;
        var max = (double)OcrEngine.MaxImageDimension;
        var scale = Math.Min(1.0, max / Math.Max(width, height));
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)Math.Max(1, Math.Round(width * scale)),
            ScaledHeight = (uint)Math.Max(1, Math.Round(height * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };

        using var bitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            transform,
            ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage).AsTask(cancellationToken).ConfigureAwait(false);

        var result = await _engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);
        var lines = result.Lines
            .Select(line => new OcrLine(line.Words
                .Select(w => new OcrWord(
                    w.Text,
                    w.BoundingRect.X / scale,
                    w.BoundingRect.Y / scale,
                    w.BoundingRect.Width / scale,
                    w.BoundingRect.Height / scale))
                .ToList()))
            .Where(l => l.Words.Count > 0)
            .ToList();

        _logger.LogDebug("OCR {File}: {Lines} line(s)", Path.GetFileName(imagePath), lines.Count);
        return new OcrResult(lines, width, height, _engine.RecognizerLanguage.LanguageTag);
    }
}
