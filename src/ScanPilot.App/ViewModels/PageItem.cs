using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media.Imaging;
using ScanPilot.Core.Scanning;

namespace ScanPilot.App.ViewModels;

/// <summary>A page in the workspace. Edits replace the file; the previous versions are kept for undo.</summary>
public sealed partial class PageItem : ObservableObject
{
    private readonly Stack<ScannedPage> _history = new();

    public PageItem(ScannedPage page, int number)
    {
        Page = page;
        Number = number;
        Thumbnail = CreateImage(page.FilePath, 240);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Details))]
    public partial ScannedPage Page { get; private set; }

    [ObservableProperty]
    public partial BitmapImage Thumbnail { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    public partial int Number { get; set; }

    public string Label => Page.Caption is { } caption
        ? $"Page {Number} · {caption}"
        : Page.IsBackSide ? $"Page {Number} · back" : $"Page {Number}";

    public string Details => $"{Page.WidthPixels}×{Page.HeightPixels} px · {Page.Dpi} dpi";

    public bool CanUndo => _history.Count > 0;

    public void Replace(ScannedPage edited)
    {
        _history.Push(Page);
        SetPage(edited);
    }

    public void Undo()
    {
        if (_history.TryPop(out var previous))
        {
            SetPage(previous);
        }
    }

    /// <summary>Decodes at a limited width so big scans never load at full resolution on screen.</summary>
    public static BitmapImage CreateImage(string path, int decodeWidth) => new()
    {
        DecodePixelWidth = decodeWidth,
        UriSource = new Uri(path),
    };

    private void SetPage(ScannedPage page)
    {
        Page = page;
        Thumbnail = CreateImage(page.FilePath, 240);
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(CanUndo));
    }
}
