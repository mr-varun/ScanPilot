using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using PdfSharp.Pdf.IO;
using ScanPilot.Core.Ocr;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;
using ScanPilot.Export;
using ScanPilot.Imaging;
using ScanPilot.Ocr;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

public sealed class OcrTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly WindowsOcrService _ocr = new(NullLogger<WindowsOcrService>.Instance);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Windows_ocr_reads_printed_text_with_word_positions()
    {
        if (!_ocr.IsAvailable)
        {
            Assert.Skip("No Windows OCR language installed on this machine.");
        }

        var path = RenderText(["INVOICE NUMBER 4821", "SCANPILOT TEST PAGE"]);

        var result = await _ocr.RecognizeAsync(path, TestContext.Current.CancellationToken);

        Assert.Contains("INVOICE", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("4821", result.Text);
        Assert.Contains("SCANPILOT", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((1600, 600), (result.ImageWidth, result.ImageHeight));

        var invoice = result.Lines.SelectMany(l => l.Words).First(w => w.Text.Contains("INVOICE", StringComparison.OrdinalIgnoreCase));
        Assert.InRange(invoice.X, 60, 140);   // text starts at x = 100
        Assert.InRange(invoice.Y, 90, 200);   // first line, near the top
    }

    [Fact]
    public void Searchable_pdf_gets_an_invisible_text_layer()
    {
        var path = RenderText(["HELLO"]);
        var ocr = new OcrResult([new OcrLine([new OcrWord("HELLO", 100, 120, 400, 90), new OcrWord("WORLD", 560, 120, 420, 90)])], 1600, 600, "en");
        var export = new ExportService(NullLogger<ExportService>.Instance);
        var request = new ExportRequest
        {
            Pages = [new ExportPage(path, 300, ColorMode.Grayscale)],
            Format = OutputFormat.Pdf,
            OutputFolder = Path.Combine(_temp.Root, "out"),
            Ocr = [ocr],
        };

        var result = export.Export(request, DateTime.Now, TestContext.Current.CancellationToken);

        using var pdf = PdfReader.Open(result.Files[0].Path, PdfDocumentOpenMode.Import);
        var page = pdf.Pages[0];
        var content = Encoding.Latin1.GetString(page.Contents.Elements.GetDictionary(0)!.Stream.UnfilteredValue);
        Assert.Equal(2, CountOf(content, "Tj"));                       // one text run per word
        Assert.NotNull(page.Resources.Elements.GetDictionary("/Font"));  // a font with ToUnicode for copy/search
    }

    [Fact]
    public void Pdf_without_ocr_has_no_text()
    {
        var path = RenderText(["HELLO"]);
        var export = new ExportService(NullLogger<ExportService>.Instance);
        var request = new ExportRequest
        {
            Pages = [new ExportPage(path, 300, ColorMode.Grayscale)],
            Format = OutputFormat.Pdf,
            OutputFolder = Path.Combine(_temp.Root, "out"),
        };

        var result = export.Export(request, DateTime.Now, TestContext.Current.CancellationToken);

        using var pdf = PdfReader.Open(result.Files[0].Path, PdfDocumentOpenMode.Import);
        var content = Encoding.Latin1.GetString(pdf.Pages[0].Contents.Elements.GetDictionary(0)!.Stream.UnfilteredValue);
        Assert.Equal(0, CountOf(content, "Tj"));
    }

    private static int CountOf(string text, string token) =>
        text.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Count(t => t == token);

    private string RenderText(string[] lines)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(1600, 600, SKColorType.Gray8, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.White);
        using (var canvas = new SKCanvas(bitmap))
        using (var font = new SKFont(SKTypeface.FromFamilyName("Arial"), 72))
        using (var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true })
        {
            for (var i = 0; i < lines.Length; i++)
            {
                canvas.DrawText(lines[i], 100, 200 + (i * 150), SKTextAlign.Left, font, ink);
            }
        }

        var path = Path.Combine(_temp.Root, Guid.NewGuid().ToString("N") + ".png");
        ImageOps.SavePng(bitmap, path, 300);
        return path;
    }
}
