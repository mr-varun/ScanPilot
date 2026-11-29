using Microsoft.Extensions.Logging;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using ScanPilot.Core.Export;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;
using ScanPilot.Imaging;
using SkiaSharp;

namespace ScanPilot.Export;

public interface IExportService
{
    Task<ExportResult> ExportAsync(ExportRequest request, CancellationToken cancellationToken = default);
}

public sealed class ExportService(ILogger<ExportService> logger) : IExportService
{
    public Task<ExportResult> ExportAsync(ExportRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => Export(request, DateTime.Now, cancellationToken), cancellationToken);

    internal ExportResult Export(ExportRequest request, DateTime now, CancellationToken ct)
    {
        if (request.Pages.Count == 0)
        {
            throw new ArgumentException("There are no pages to save.", nameof(request));
        }

        Directory.CreateDirectory(request.OutputFolder);
        using var pages = new PageSource(request);

        var result = request.Format switch
        {
            OutputFormat.Pdf => ExportPdf(request, pages, now, ct),
            OutputFormat.Jpeg or OutputFormat.Png => ExportImages(request, pages, now, ct),
            _ => throw new NotSupportedException($"{request.Format} export is not available yet."),
        };

        logger.LogInformation(
            "Exported {Count} page(s) as {Format} → {Files} ({Bytes} bytes, quality {Quality}, scale {Scale:0.##}, fits {Fits})",
            request.Pages.Count,
            request.Format,
            string.Join(", ", result.Files.Select(f => Path.GetFileName(f.Path))),
            result.TotalBytes,
            result.JpegQuality,
            result.Scale,
            result.FitsTarget);
        return result;
    }

    private static ExportResult ExportPdf(ExportRequest request, PageSource pages, DateTime now, CancellationToken ct)
    {
        var lossless = request.Size.IsLossless;
        var usesQuality = !lossless && pages.Pages.Any(p => p.ColorMode != ColorMode.BlackWhite);
        var fit = SizeFitter.Run(request.Size, (q, s) => BuildPdf(pages, q, s, lossless, request.Ocr, ct), usesQuality);

        var name = FileNamer.NextAvailable(request.OutputFolder, request.FileNameTemplate, now, [""], ".pdf");
        var path = Path.Combine(request.OutputFolder, name + ".pdf");
        File.WriteAllBytes(path, fit.Bytes);

        using var first = pages.Get(0, fit.Scale);
        var file = new ExportedFile(path, fit.Bytes.Length, first.Bitmap.Width, first.Bitmap.Height, first.Dpi);
        return new ExportResult([file], fit.Fits, usesQuality ? fit.Quality : null, fit.Scale);
    }

    private static ExportResult ExportImages(ExportRequest request, PageSource pages, DateTime now, CancellationToken ct)
    {
        var jpeg = request.Format == OutputFormat.Jpeg;
        var ext = jpeg ? ".jpg" : ".png";
        var suffixes = pages.Count == 1 ? [""] : Enumerable.Range(1, pages.Count).Select(i => $"_p{i}").ToList();
        var name = FileNamer.NextAvailable(request.OutputFolder, request.FileNameTemplate, now, suffixes, ext);

        var files = new List<ExportedFile>();
        var allFit = true;
        int? minQuality = null;
        var minScale = 1.0;

        for (var i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var index = i;
            var fit = SizeFitter.Run(
                request.Size,
                (q, s) =>
                {
                    using var page = pages.Get(index, s);
                    return jpeg ? ImageOps.EncodeJpeg(page.Bitmap, q, page.Dpi) : ImageOps.EncodePng(page.Bitmap, page.Dpi);
                },
                usesQuality: jpeg && !request.Size.IsLossless);

            var path = Path.Combine(request.OutputFolder, name + suffixes[i] + ext);
            File.WriteAllBytes(path, fit.Bytes);

            using var final = pages.Get(index, fit.Scale);
            files.Add(new ExportedFile(path, fit.Bytes.Length, final.Bitmap.Width, final.Bitmap.Height, final.Dpi));
            allFit &= fit.Fits;
            if (jpeg)
            {
                minQuality = Math.Min(minQuality ?? int.MaxValue, fit.Quality);
            }

            minScale = Math.Min(minScale, fit.Scale);
        }

        return new ExportResult(files, allFit, minQuality, minScale);
    }

    private static byte[] BuildPdf(PageSource pages, int quality, double scale, bool lossless, IReadOnlyList<Core.Ocr.OcrResult?>? ocr, CancellationToken ct)
    {
        using var document = new PdfDocument();
        document.Info.Creator = "ScanPilot";
        document.Options.CompressContentStreams = true;
        document.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;

        var streams = new List<MemoryStream>();
        try
        {
            for (var i = 0; i < pages.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                using var page = pages.Get(i, scale);

                // Text-only B&W pages compress far better losslessly; everything else as JPEG.
                var png = lossless || pages.Pages[i].ColorMode == ColorMode.BlackWhite;
                var bytes = png ? ImageOps.EncodePng(page.Bitmap, page.Dpi) : ImageOps.EncodeJpeg(page.Bitmap, quality, page.Dpi);
                var stream = new MemoryStream(bytes, writable: false);
                streams.Add(stream);

                var image = XImage.FromStream(stream);
                var pdfPage = document.AddPage();

                // Physical page size stays the same whatever the pixel scale.
                var widthPt = page.Bitmap.Width / (double)page.Dpi * 72;
                var heightPt = page.Bitmap.Height / (double)page.Dpi * 72;
                pdfPage.Width = XUnit.FromPoint(widthPt);
                pdfPage.Height = XUnit.FromPoint(heightPt);
                using var gfx = XGraphics.FromPdfPage(pdfPage);
                gfx.DrawImage(image, 0, 0, widthPt, heightPt);
                if (ocr is not null && i < ocr.Count && ocr[i] is { IsEmpty: false } text)
                {
                    TextLayer.Draw(gfx, text, widthPt, heightPt);
                }
            }

            using var output = new MemoryStream();
            document.Save(output, false);
            return output.ToArray();
        }
        finally
        {
            foreach (var s in streams)
            {
                s.Dispose();
            }
        }
    }

}
