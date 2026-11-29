using Microsoft.UI.Xaml.Media.Imaging;
using ScanPilot.Core.Scanning;

namespace ScanPilot.App.ViewModels;

/// <summary>A scanned page as shown in the thumbnail strip.</summary>
public sealed class PageItem
{
    private PageItem(ScannedPage page, int number)
    {
        Page = page;
        Number = number;
        Thumbnail = new BitmapImage
        {
            DecodePixelWidth = 240, // decode small: never load full-resolution scans for thumbnails
            UriSource = new Uri(page.FilePath),
        };
    }

    public ScannedPage Page { get; }

    public int Number { get; }

    public BitmapImage Thumbnail { get; }

    public string Label => Page.IsBackSide ? $"Page {Number} · back" : $"Page {Number}";

    public string Details => $"{Page.WidthPixels}×{Page.HeightPixels} · {Page.Dpi} dpi";

    public static PageItem Create(ScannedPage page, int number) => new(page, number);
}
