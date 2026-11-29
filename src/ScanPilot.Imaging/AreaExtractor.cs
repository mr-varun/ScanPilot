using ScanPilot.Core.Scanning;

namespace ScanPilot.Imaging;

/// <summary>Cuts several boxes out of one full scan, each becoming its own page.</summary>
public static class AreaExtractor
{
    /// <param name="newPagePath">Gives a fresh file path for each cut-out page.</param>
    public static IReadOnlyList<ScannedPage> Extract(ScannedPage fullScan, IReadOnlyList<ScanArea> areas, Func<string> newPagePath)
    {
        using var source = ImageOps.Load(fullScan.FilePath);
        var pages = new List<ScannedPage>(areas.Count);
        for (var i = 0; i < areas.Count; i++)
        {
            var area = areas[i];
            using var cut = ImageOps.Crop(source, area.Rect);
            var path = newPagePath();
            ImageOps.SavePng(cut, path, fullScan.Dpi);
            pages.Add(new ScannedPage(fullScan.Index + i, path, cut.Width, cut.Height, fullScan.Dpi, fullScan.ColorMode)
            {
                Caption = area.Caption,
            });
        }

        return pages;
    }
}
