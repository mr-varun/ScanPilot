using CommunityToolkit.Mvvm.ComponentModel;
using ScanPilot.Core.Editing;
using ScanPilot.Core.Printing;

namespace ScanPilot.App.ViewModels;

/// <summary>Options of the "Print sheet" dialog (many copies of one photo on photo paper or A4).</summary>
public sealed partial class PrintSheetViewModel : ObservableObject
{
    private readonly double _pageRatio;

    /// <param name="pageWidthPx">Size of the page being copied, to warn when its shape does not match.</param>
    public PrintSheetViewModel(int pageWidthPx, int pageHeightPx)
    {
        _pageRatio = pageHeightPx > 0 ? (double)pageWidthPx / pageHeightPx : 1;

        // Photo before sheet: changing either recomputes Capacity, which needs both.
        SelectedPhoto = PhotoSizes[0];
        SelectedSheet = SheetSize.Photo4x6;
        CutLines = true;
        Copies = Capacity;
    }

    public IReadOnlyList<SheetSize> Sheets { get; } = SheetSize.All;

    /// <summary>Real-world photo sizes (shapes without a physical size are left out).</summary>
    public IReadOnlyList<CropAspect> PhotoSizes { get; } =
        CropAspect.All.Where(a => a.Short is "Photo" or "Stamp photo" or "Visa photo" or "ID card" && a.WidthMm is <= 90).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Capacity), nameof(Summary))]
    public partial SheetSize SelectedSheet { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Capacity), nameof(Summary), nameof(ShapeWarning), nameof(HasShapeWarning))]
    public partial CropAspect SelectedPhoto { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial double Copies { get; set; }

    [ObservableProperty]
    public partial bool CutLines { get; set; }

    public int Capacity => SelectedSheet is null || SelectedPhoto is null
        ? 0
        : SheetPlanner.Capacity(SelectedSheet, SelectedPhoto.WidthMm ?? 35, SelectedPhoto.HeightMm ?? 45);

    public string Summary => Capacity == 0
        ? "This photo size does not fit on this paper."
        : $"{CopiesToPrint} of {Capacity} possible copies on {SelectedSheet.Name}. Print at 100 % (\"actual size\"), not \"fit to page\".";

    public int CopiesToPrint => Math.Clamp(double.IsNaN(Copies) ? Capacity : (int)Copies, 1, Math.Max(1, Capacity));

    public bool HasShapeWarning => ShapeWarning is not null;

    /// <summary>The page is trimmed to the photo shape; warn when that would cut a lot.</summary>
    public string? ShapeWarning
    {
        get
        {
            if (SelectedPhoto is null)
            {
                return null;
            }

            var ratio = SelectedPhoto.Ratio ?? 1;
            return Math.Abs(_pageRatio - ratio) / ratio > 0.06
                ? $"This page is not cropped to {SelectedPhoto.Name} yet, so its edges will be trimmed. For best results, crop it first with the same shape."
                : null;
        }
    }

    partial void OnSelectedSheetChanged(SheetSize value) => Copies = Capacity;

    partial void OnSelectedPhotoChanged(CropAspect value) => Copies = Capacity;

    public SheetLayout BuildLayout() =>
        SheetPlanner.Plan(SelectedSheet, SelectedPhoto.WidthMm ?? 35, SelectedPhoto.HeightMm ?? 45, CopiesToPrint);
}
