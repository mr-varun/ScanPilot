using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Media.Imaging;
using ScanPilot.App.Services;
using ScanPilot.Core.Editing;
using ScanPilot.Core.Ocr;
using ScanPilot.Core.Printing;
using ScanPilot.Core.Scanning;
using ScanPilot.Imaging;
using SkiaSharp;

namespace ScanPilot.App.ViewModels;

public sealed partial class EditorViewModel : ObservableObject
{
    private const int PreviewDecodeWidth = 1600;

    private readonly ILogger<EditorViewModel> _logger;
    private readonly IOcrService _ocr;
    private PageItem? _watched;

    public EditorViewModel(DocumentWorkspace workspace, IOcrService ocr, ILogger<EditorViewModel> logger)
    {
        Workspace = workspace;
        _ocr = ocr;
        _logger = logger;
        SelectedAspect = CropAspect.Free;
        workspace.PropertyChanged += OnWorkspaceChanged;
        workspace.Pages.CollectionChanged += (_, _) => NotifyCommands();
        Watch(workspace.Current ??= workspace.Pages.FirstOrDefault());
    }

    public DocumentWorkspace Workspace { get; }

    public Notice Notice { get; } = new();

    public IReadOnlyList<CropAspect> Aspects { get; } = CropAspect.All;

    [ObservableProperty]
    public partial BitmapImage? Preview { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotCropping))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCropCommand), nameof(CancelCropCommand), nameof(StartCropCommand))]
    public partial bool IsCropping { get; set; }

    public bool IsNotCropping => !IsCropping;

    [ObservableProperty]
    public partial CropAspect SelectedAspect { get; set; }

    /// <summary>Set by the crop control when the user finishes dragging.</summary>
    public CropRect Crop { get; set; } = CropRect.Full;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public bool HasCurrent => Workspace.Current is not null;

    public string CurrentTitle => Workspace.Current is { } p ? $"{p.Label} · {p.Details}" : "No page";

    /// <summary>Raised when the crop frame should be reset to the selected shape.</summary>
    public event EventHandler? CropShapeRequested;

    partial void OnSelectedAspectChanged(CropAspect value)
    {
        if (IsCropping)
        {
            CropShapeRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool CanEdit() => Workspace.Current is not null && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanStartCrop))]
    private void StartCrop()
    {
        IsCropping = true;
        CropShapeRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool CanStartCrop() => CanEdit() && !IsCropping;

    [RelayCommand(CanExecute = nameof(IsCropping))]
    private async Task ApplyCropAsync()
    {
        var crop = Crop;
        IsCropping = false;
        if (!crop.IsFull)
        {
            await EditAsync(source => ImageOps.Crop(source, crop), "crop");
        }
    }

    [RelayCommand(CanExecute = nameof(IsCropping))]
    private void CancelCrop() => IsCropping = false;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task RotateLeftAsync() => EditAsync(source => ImageOps.Rotate(source, 270), "rotate");

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task RotateRightAsync() => EditAsync(source => ImageOps.Rotate(source, 90), "rotate");

    // ───────────── Automatic fixes ─────────────
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task StraightenAsync()
    {
        var changed = await EditAsync(source => PageAnalysis.Straighten(source), "straighten");
        if (!changed)
        {
            Notice.Show(new SaveOutcome(Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational, "Already straight", "This page is not tilted.", null, null));
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task AutoCropAsync()
    {
        var changed = await EditAsync(
            source => PageAnalysis.FindContent(source) is { } crop ? ImageOps.Crop(source, crop) : null,
            "crop");
        if (!changed)
        {
            Notice.Show(new SaveOutcome(Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational, "Nothing to crop", "The content already fills the page. Use Crop to cut by hand.", null, null));
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task CopyTextAsync()
    {
        if (Workspace.Current is not { } item)
        {
            return;
        }

        if (!_ocr.IsAvailable)
        {
            Notice.ShowError("Text recognition needs a Windows language with OCR. Add one in Windows Settings → Time & language → Language.");
            return;
        }

        IsBusy = true;
        NotifyCommands();
        try
        {
            var result = await _ocr.RecognizeAsync(item.Page.FilePath);
            if (result.IsEmpty)
            {
                Notice.Show(new SaveOutcome(Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning, "No text found", "Try a higher resolution (300 dpi) or Straighten first.", null, null));
                return;
            }

            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(result.Text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            var words = result.Lines.Sum(l => l.Words.Count);
            Notice.Show(new SaveOutcome(Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success, "Text copied", $"{words} words copied to the clipboard ({_ocr.LanguageName}). Paste with Ctrl+V.", null, null));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OCR failed");
            Notice.ShowError("Could not read the text on this page. Details were written to the log file.");
        }
        finally
        {
            IsBusy = false;
            NotifyCommands();
        }
    }

    // ───────────── Adjust (live preview) ─────────────
    private SKBitmap? _adjustSource;
    private CancellationTokenSource? _previewCts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotAdjusting))]
    public partial bool IsAdjusting { get; set; }

    public bool IsNotAdjusting => !IsAdjusting;

    [ObservableProperty]
    public partial double Brightness { get; set; }

    [ObservableProperty]
    public partial double Contrast { get; set; }

    [ObservableProperty]
    public partial double Saturation { get; set; }

    [ObservableProperty]
    public partial double Sharpen { get; set; }

    /// <summary>0 = original colors, 1 = grayscale, 2 = black &amp; white.</summary>
    [ObservableProperty]
    public partial int ModeIndex { get; set; }

    [ObservableProperty]
    public partial bool WhitenBackground { get; set; }

    [ObservableProperty]
    public partial bool ApplyToAllPages { get; set; }

    private Adjustments CurrentAdjustments => new()
    {
        Brightness = (int)Brightness,
        Contrast = (int)Contrast,
        Saturation = (int)Saturation,
        Sharpen = (int)Sharpen,
        Mode = (FilterMode)Math.Clamp(ModeIndex, 0, 2),
        WhitenBackground = WhitenBackground,
    };

    partial void OnBrightnessChanged(double value) => SchedulePreview();

    partial void OnContrastChanged(double value) => SchedulePreview();

    partial void OnSaturationChanged(double value) => SchedulePreview();

    partial void OnSharpenChanged(double value) => SchedulePreview();

    partial void OnModeIndexChanged(int value) => SchedulePreview();

    partial void OnWhitenBackgroundChanged(bool value) => SchedulePreview();

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task StartAdjustAsync()
    {
        if (Workspace.Current is not { } item)
        {
            return;
        }

        IsCropping = false;
        var path = item.Page.FilePath;
        _adjustSource?.Dispose();
        _adjustSource = await Task.Run(() =>
        {
            using var full = ImageOps.Load(path);
            var scale = Math.Min(1.0, 1400.0 / Math.Max(full.Width, full.Height));
            return ImageOps.Scale(full, scale);
        });
        ResetAdjustValues();
        IsAdjusting = true;
    }

    [RelayCommand]
    private void AutoAdjust()
    {
        if (_adjustSource is null)
        {
            return;
        }

        var auto = ImageFilters.Auto(_adjustSource);
        Brightness = auto.Brightness;
        Contrast = auto.Contrast;
        Saturation = auto.Saturation;
        Sharpen = auto.Sharpen;
        WhitenBackground = auto.WhitenBackground;
    }

    [RelayCommand]
    private void ResetAdjust() => ResetAdjustValues();

    [RelayCommand]
    private void CancelAdjust()
    {
        IsAdjusting = false;
        _adjustSource?.Dispose();
        _adjustSource = null;
        RefreshPreview();
    }

    [RelayCommand]
    private async Task ApplyAdjustAsync()
    {
        var adjustments = CurrentAdjustments;
        var all = ApplyToAllPages;
        CancelAdjust();
        if (adjustments.IsIdentity)
        {
            return;
        }

        if (!all)
        {
            await EditAsync(source => ImageFilters.Apply(source, adjustments), "adjust", ModeFor(adjustments));
            return;
        }

        var current = Workspace.Current;
        foreach (var page in Workspace.Pages.ToList())
        {
            Workspace.Current = page;
            await EditAsync(source => ImageFilters.Apply(source, adjustments), "adjust", ModeFor(adjustments));
        }

        Workspace.Current = current;
    }

    private void ResetAdjustValues()
    {
        Brightness = 0;
        Contrast = 0;
        Saturation = 0;
        Sharpen = 0;
        ModeIndex = 0;
        WhitenBackground = false;
        SchedulePreview();
    }

    private void SchedulePreview()
    {
        if (_adjustSource is null)
        {
            return;
        }

        _previewCts?.Cancel();
        var cts = _previewCts = new CancellationTokenSource();
        var source = _adjustSource;
        var adjustments = CurrentAdjustments;
        _ = RenderPreviewAsync(source, adjustments, cts.Token);
    }

    private async Task RenderPreviewAsync(SKBitmap source, Adjustments adjustments, CancellationToken ct)
    {
        try
        {
            await Task.Delay(90, ct); // let slider drags settle
            var png = await Task.Run(
                () =>
                {
                    using var adjusted = ImageFilters.Apply(source, adjustments);
                    return ImageOps.EncodePng(adjusted, 96);
                },
                ct);
            if (ct.IsCancellationRequested || !IsAdjusting && _adjustSource is null)
            {
                return;
            }

            var image = new BitmapImage();
            using var stream = new MemoryStream(png);
            await image.SetSourceAsync(stream.AsRandomAccessStream());
            if (!ct.IsCancellationRequested)
            {
                Preview = image;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
            // The adjust panel was closed while rendering.
        }
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        Workspace.Current?.Undo();
        RefreshPreview();
    }

    private bool CanUndo() => Workspace.Current?.CanUndo == true && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void DeletePage()
    {
        if (Workspace.Current is { } page)
        {
            var index = Workspace.Pages.IndexOf(page);
            Workspace.Remove(page);
            Workspace.Current = Workspace.Pages.Count == 0 ? null : Workspace.Pages[Math.Min(index, Workspace.Pages.Count - 1)];
        }
    }

    /// <summary>Makes a new page with many copies of the current one (passport photo sheet).</summary>
    public async Task CreatePrintSheetAsync(SheetLayout layout, bool cutLines, string photoName)
    {
        if (Workspace.Current is not { } item)
        {
            return;
        }

        IsBusy = true;
        NotifyCommands();
        try
        {
            var source = item.Page.FilePath;
            var path = Workspace.Session.NewPagePath(".png");
            var (width, height) = await Task.Run(() => PrintSheetRenderer.RenderToFile(source, layout, path, cutLines));
            var sheet = new ScannedPage(0, path, width, height, PrintSheetRenderer.DefaultDpi, ColorMode.Color)
            {
                Caption = $"Print sheet · {layout.Count} × {photoName}",
            };
            Workspace.Current = Workspace.Add(sheet);
            Notice.Show(new SaveOutcome(
                Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success,
                "Print sheet ready",
                $"{layout.Count} copies on {layout.Sheet.Name}. Save it as PDF or JPG and print at 100 % (actual size).",
                null,
                null));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Print sheet failed");
            Notice.ShowError("Could not make the print sheet. Details were written to the log file.");
        }
        finally
        {
            IsBusy = false;
            NotifyCommands();
        }
    }

    /// <summary>Runs an image operation on the current page (off the UI thread) and keeps the old version for Undo.</summary>
    /// <param name="operation">Returns the new image, or null when nothing needs to change.</param>
    /// <returns>True when the page changed.</returns>
    private async Task<bool> EditAsync(Func<SKBitmap, SKBitmap?> operation, string what, ColorMode? newMode = null)
    {
        if (Workspace.Current is not { } item)
        {
            return false;
        }

        IsBusy = true;
        NotifyCommands();
        try
        {
            var page = item.Page;
            var path = Workspace.Session.NewPagePath(".png");
            var size = await Task.Run(() =>
            {
                using var source = ImageOps.Load(page.FilePath);
                using var result = operation(source);
                if (result is null)
                {
                    return ((int Width, int Height, bool Gray)?)null;
                }

                ImageOps.SavePng(result, path, page.Dpi);
                return (result.Width, result.Height, result.ColorType == SKColorType.Gray8);
            });

            if (size is not { } s)
            {
                return false;
            }

            var mode = newMode ?? (s.Gray && page.ColorMode == ColorMode.Color ? ColorMode.Grayscale : page.ColorMode);
            item.Replace(page with { FilePath = path, WidthPixels = s.Width, HeightPixels = s.Height, ColorMode = mode });
            RefreshPreview();
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Editor {Operation} failed", what);
            Notice.ShowError($"Could not {what} the page. Details were written to the log file.");
            return false;
        }
        finally
        {
            IsBusy = false;
            NotifyCommands();
        }
    }

    private void OnWorkspaceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentWorkspace.Current))
        {
            IsCropping = false;
            Watch(Workspace.Current);
        }
    }

    private void Watch(PageItem? page)
    {
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnPageChanged;
        }

        _watched = page;
        if (page is not null)
        {
            page.PropertyChanged += OnPageChanged;
        }

        RefreshPreview();
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PageItem.Page) or nameof(PageItem.Number))
        {
            OnPropertyChanged(nameof(CurrentTitle));
        }
    }

    private void RefreshPreview()
    {
        var page = Workspace.Current;
        Preview = page is null ? null : PageItem.CreateImage(page.Page.FilePath, Math.Min(PreviewDecodeWidth, page.Page.WidthPixels));
        OnPropertyChanged(nameof(HasCurrent));
        OnPropertyChanged(nameof(CurrentTitle));
        NotifyCommands();
    }

    private void NotifyCommands()
    {
        StartCropCommand.NotifyCanExecuteChanged();
        RotateLeftCommand.NotifyCanExecuteChanged();
        RotateRightCommand.NotifyCanExecuteChanged();
        UndoCommand.NotifyCanExecuteChanged();
        DeletePageCommand.NotifyCanExecuteChanged();
        StraightenCommand.NotifyCanExecuteChanged();
        AutoCropCommand.NotifyCanExecuteChanged();
        CopyTextCommand.NotifyCanExecuteChanged();
        StartAdjustCommand.NotifyCanExecuteChanged();
    }

    private static ColorMode? ModeFor(Adjustments a) => a.Mode switch
    {
        FilterMode.BlackWhite => ColorMode.BlackWhite,
        FilterMode.Grayscale => ColorMode.Grayscale,
        _ => null,
    };
}
