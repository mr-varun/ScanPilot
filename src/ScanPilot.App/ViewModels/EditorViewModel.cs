using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Media.Imaging;
using ScanPilot.App.Services;
using ScanPilot.Core.Editing;
using ScanPilot.Imaging;
using SkiaSharp;

namespace ScanPilot.App.ViewModels;

public sealed partial class EditorViewModel : ObservableObject
{
    private const int PreviewDecodeWidth = 1600;

    private readonly ILogger<EditorViewModel> _logger;
    private PageItem? _watched;

    public EditorViewModel(DocumentWorkspace workspace, ILogger<EditorViewModel> logger)
    {
        Workspace = workspace;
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

    private async Task EditAsync(Func<SKBitmap, SKBitmap> operation, string what)
    {
        if (Workspace.Current is not { } item)
        {
            return;
        }

        IsBusy = true;
        NotifyCommands();
        try
        {
            var page = item.Page;
            var path = Workspace.Session.NewPagePath(".png");
            var (width, height) = await Task.Run(() =>
            {
                using var source = ImageOps.Load(page.FilePath);
                using var result = operation(source);
                ImageOps.SavePng(result, path, page.Dpi);
                return (result.Width, result.Height);
            });

            item.Replace(page with { FilePath = path, WidthPixels = width, HeightPixels = height });
            RefreshPreview();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Editor {Operation} failed", what);
            Notice.ShowError($"Could not {what} the page. Details were written to the log file.");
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
    }
}
