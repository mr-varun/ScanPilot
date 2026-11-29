using PdfSharp.Drawing;
using PdfSharp.Pdf;
using ScanPilot.Core.Ocr;

namespace ScanPilot.Export;

/// <summary>
/// Writes recognized words as invisible text exactly over the scanned words, so the PDF can be
/// searched (Ctrl+F) and text can be selected and copied, while it still looks like the scan.
/// </summary>
internal static class TextLayer
{
    private static readonly XBrush Invisible = new XSolidBrush(XColor.FromArgb(0, 0, 0, 0));

    public static void Draw(XGraphics gfx, OcrResult ocr, double pageWidthPt, double pageHeightPt)
    {
        WindowsFontResolver.EnsureInstalled();
        var sx = pageWidthPt / ocr.ImageWidth;
        var sy = pageHeightPt / ocr.ImageHeight;
        var options = new XPdfFontOptions(PdfFontEncoding.Unicode);

        foreach (var word in ocr.Lines.SelectMany(l => l.Words))
        {
            if (string.IsNullOrWhiteSpace(word.Text) || word.Width <= 0 || word.Height <= 0)
            {
                continue;
            }

            var heightPt = word.Height * sy;
            var font = new XFont(WindowsFontResolver.Family, Math.Max(1, heightPt * 0.9), XFontStyleEx.Regular, options);
            var measured = gfx.MeasureString(word.Text, font).Width;
            if (measured <= 0)
            {
                continue;
            }

            // Stretch the word horizontally so a text selection covers exactly the scanned word.
            var state = gfx.Save();
            gfx.TranslateTransform(word.X * sx, (word.Y + word.Height) * sy);
            gfx.ScaleTransform(word.Width * sx / measured, 1);
            gfx.DrawString(word.Text, font, Invisible, 0, -heightPt * 0.15, XStringFormats.BaseLineLeft);
            gfx.Restore(state);
        }
    }
}
