using ScanPilot.Core.Scanning;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ScanPilot.Import;

/// <summary>
/// Turns existing files into workspace pages: every PDF page and every image frame (multi-page TIFF)
/// becomes a PNG page. Uses Windows' own PDF and image decoders.
/// </summary>
public sealed class FileImporter
{
    /// <summary>File types offered in the Open dialog.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".pdf", ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".jfif"];

    /// <summary>PDF pages are rendered at this resolution.</summary>
    public const int PdfDpi = 200;

    public static bool CanImport(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public async Task<IReadOnlyList<ScannedPage>> ImportAsync(string path, ScanSession session, CancellationToken ct = default)
    {
        if (!CanImport(path))
        {
            throw new ScannerException($"ScanPilot cannot open {Path.GetExtension(path)} files. Use PDF, JPG, PNG, TIFF or BMP.");
        }

        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask(ct).ConfigureAwait(false);
        return Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            ? await ImportPdfAsync(file, session, ct).ConfigureAwait(false)
            : await ImportImageAsync(file, session, ct).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<ScannedPage>> ImportPdfAsync(StorageFile file, ScanSession session, CancellationToken ct)
    {
        PdfDocument document;
        try
        {
            document = await PdfDocument.LoadFromFileAsync(file).AsTask(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex.HResult == unchecked((int)0x8007052B) || ex is UnauthorizedAccessException)
        {
            throw new ScannerException($"\"{file.Name}\" is password-protected. Open it in a PDF reader, save a copy without the password, and import that.", ex);
        }

        var pages = new List<ScannedPage>();
        for (uint i = 0; i < document.PageCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var page = document.GetPage(i);
            var widthPx = (uint)Math.Round(page.Size.Width / 96.0 * PdfDpi); // page size is in 1/96 inch
            var path = session.NewPagePath(".png");
            using (var stream = await OpenWriteAsync(path).ConfigureAwait(false))
            {
                await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = widthPx, BitmapEncoderId = BitmapEncoder.PngEncoderId }).AsTask(ct).ConfigureAwait(false);
            }

            var (w, h) = await SizeOfAsync(path, ct).ConfigureAwait(false);
            pages.Add(new ScannedPage((int)i + 1, path, w, h, PdfDpi, ColorMode.Color)
            {
                Caption = document.PageCount > 1 ? $"{Title(file)} p{i + 1}" : Title(file),
            });
        }

        return pages;
    }

    private static async Task<IReadOnlyList<ScannedPage>> ImportImageAsync(StorageFile file, ScanSession session, CancellationToken ct)
    {
        using var input = await file.OpenAsync(FileAccessMode.Read).AsTask(ct).ConfigureAwait(false);
        BitmapDecoder decoder;
        try
        {
            decoder = await BitmapDecoder.CreateAsync(input).AsTask(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new ScannerException($"\"{file.Name}\" could not be read as an image. It may be damaged, or Windows lacks the codec (e.g. HEIC needs the free HEIF extension).", ex);
        }

        var pages = new List<ScannedPage>();
        for (uint frameIndex = 0; frameIndex < decoder.FrameCount; frameIndex++)
        {
            ct.ThrowIfCancellationRequested();
            var frame = await decoder.GetFrameAsync(frameIndex).AsTask(ct).ConfigureAwait(false);
            using var bitmap = await frame.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform(),
                ExifOrientationMode.RespectExifOrientation, // phone photos stand the right way up
                ColorManagementMode.ColorManageToSRgb).AsTask(ct).ConfigureAwait(false);

            var path = session.NewPagePath(".png");
            var dpi = SensibleDpi(frame.DpiX, bitmap.PixelWidth, bitmap.PixelHeight);
            using (var stream = await OpenWriteAsync(path).ConfigureAwait(false))
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream).AsTask(ct).ConfigureAwait(false);
                encoder.SetSoftwareBitmap(bitmap);
                encoder.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, dpi, dpi, BufferOf(bitmap));
                await encoder.FlushAsync().AsTask(ct).ConfigureAwait(false);
            }

            pages.Add(new ScannedPage((int)frameIndex + 1, path, bitmap.PixelWidth, bitmap.PixelHeight, (int)Math.Round(dpi), ColorMode.Color)
            {
                Caption = decoder.FrameCount > 1 ? $"{Title(file)} p{frameIndex + 1}" : Title(file),
            });
        }

        return pages;
    }

    /// <summary>
    /// Photos say 72/96 dpi, which would make a 4000 px phone photo a 1-metre PDF page. In that case
    /// treat the long side as A4 (11.69 in) so PDFs come out page-sized.
    /// </summary>
    internal static double SensibleDpi(double reportedDpi, int width, int height)
    {
        if (reportedDpi >= 150 && reportedDpi <= 1200)
        {
            return reportedDpi;
        }

        return Math.Clamp(Math.Max(width, height) / 11.69, 72, 600);
    }

    private static string Title(StorageFile file) => Path.GetFileNameWithoutExtension(file.Name);

    private static byte[] BufferOf(SoftwareBitmap bitmap)
    {
        var bytes = new byte[4 * bitmap.PixelWidth * bitmap.PixelHeight];
        bitmap.CopyToBuffer(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bytes));
        return bytes;
    }

    private static async Task<IRandomAccessStream> OpenWriteAsync(string path)
    {
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)!);
        var file = await folder.CreateFileAsync(Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
        return await file.OpenAsync(FileAccessMode.ReadWrite);
    }

    private static async Task<(int Width, int Height)> SizeOfAsync(string path, CancellationToken ct)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(ct).ConfigureAwait(false);
        using var stream = await file.OpenAsync(FileAccessMode.Read).AsTask(ct).ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(ct).ConfigureAwait(false);
        return ((int)decoder.PixelWidth, (int)decoder.PixelHeight);
    }
}
