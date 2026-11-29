using PdfSharp.Fonts;

namespace ScanPilot.Export;

/// <summary>
/// PDFsharp (core build) needs to be told where fonts are. ScanPilot only writes the invisible OCR
/// text layer, so one font (Arial, from the Windows fonts folder) is enough.
/// </summary>
internal sealed class WindowsFontResolver : IFontResolver
{
    public const string Family = "ScanPilotText";
    private static readonly object Gate = new();
    private static bool _installed;

    public static void EnsureInstalled()
    {
        lock (Gate)
        {
            if (_installed)
            {
                return;
            }

            GlobalFontSettings.FontResolver ??= new WindowsFontResolver();
            _installed = true;
        }
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) => new(Family);

    public byte[]? GetFont(string faceName)
    {
        var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var file in new[] { "arial.ttf", "segoeui.ttf", "calibri.ttf" })
        {
            var path = Path.Combine(fonts, file);
            if (File.Exists(path))
            {
                return File.ReadAllBytes(path);
            }
        }

        return null;
    }
}
