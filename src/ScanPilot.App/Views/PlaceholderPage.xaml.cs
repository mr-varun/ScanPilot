using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace ScanPilot.App.Views;

/// <summary>Describes a section that is planned but not built yet.</summary>
public sealed record PlaceholderInfo(string Title, string Glyph, string Milestone, IReadOnlyList<string> Features)
{
    public static PlaceholderInfo Editor { get; } = new(
        "Editor",
        "",
        "Coming in M2–M3",
        [
            "Rotate, crop, delete and reorder pages",
            "Auto-crop, deskew and perspective fix",
            "Levels, curves, brightness / contrast, sharpen",
            "Resize to exact cm / px / DPI",
            "File size control: save under a target size (e.g. 200 KB)",
            "Passport photo sheets and signature cleanup",
        ]);

    public static PlaceholderInfo Library { get; } = new(
        "Library",
        "",
        "Coming in M5",
        [
            "All your scans in one place",
            "Search for words inside scanned documents (OCR)",
            "Tags, folders and filters",
        ]);

    public static PlaceholderInfo Presets { get; } = new(
        "Presets",
        "",
        "Coming in M2",
        [
            "Create your own one-click scan profiles",
            "Per-preset file size rule (e.g. Receipt → max 300 KB)",
            "Smart file names: {date}, {counter}, {barcode}",
            "Import and share presets",
        ]);
}

public sealed partial class PlaceholderPage : Page
{
    public PlaceholderPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PlaceholderInfo info)
        {
            IconElement.Glyph = info.Glyph;
            TitleElement.Text = info.Title;
            MilestoneElement.Text = info.Milestone;
            FeatureList.ItemsSource = info.Features;
        }
    }
}
