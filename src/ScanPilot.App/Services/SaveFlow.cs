using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ScanPilot.App.ViewModels;
using ScanPilot.App.Views;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Settings;
using ScanPilot.Export;

namespace ScanPilot.App.Services;

/// <summary>What happened after Save, ready to show in an InfoBar.</summary>
public sealed record SaveOutcome(InfoBarSeverity Severity, string Title, string Message, string? Folder, string? FirstFile);

/// <summary>Shows the Save dialog and runs the export.</summary>
public sealed class SaveFlow(
    IExportService export,
    ScanPilot.Core.Ocr.IOcrService ocr,
    ScanPilot.Library.ILibraryService library,
    ScanPilot.Core.AppPaths paths,
    ISettingsService settings,
    DocumentWorkspace workspace,
    ILogger<SaveFlow> logger)
{
    /// <returns>Null when the user cancelled.</returns>
    public async Task<SaveOutcome?> RunAsync(XamlRoot xamlRoot, IReadOnlyList<PageItem> allPages, PageItem? currentPage)
    {
        if (allPages.Count == 0)
        {
            return null;
        }

        var vm = new SaveViewModel(settings, workspace.LastPreset?.ToSaveOptions())
        {
            PageCount = allPages.Count,
            CanMakeSearchable = ocr.IsAvailable,
            HasCurrentPage = currentPage is not null && allPages.Count > 1,
            OnlyCurrentPage = currentPage is not null && allPages.Count > 1,
        };
        var dialog = new SaveDialog(vm) { XamlRoot = xamlRoot, RequestedTheme = (xamlRoot.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return null;
        }

        vm.Remember();
        IReadOnlyList<PageItem> pages = vm.OnlyCurrentPage && currentPage is not null ? [currentPage] : allPages;
        var request = new ExportRequest
        {
            Pages = pages.Select(p => new ExportPage(p.Page.FilePath, p.Page.Dpi, p.Page.ColorMode)).ToList(),
            Format = vm.Format,
            Size = vm.BuildRule(),
            OutputFolder = vm.OutputFolder,
            FileNameTemplate = vm.FileNameTemplate,
            ExactPixelSize = vm.BuildPixelSize(),
        };

        try
        {
            // Searchable PDF: read the text of every page first (Windows OCR, offline).
            if (vm.Searchable && vm.Format == OutputFormat.Pdf && ocr.IsAvailable)
            {
                var texts = new List<ScanPilot.Core.Ocr.OcrResult?>();
                foreach (var page in pages)
                {
                    texts.Add(await ocr.RecognizeAsync(page.Page.FilePath));
                }

                request = request with { Ocr = texts };
            }

            var result = await export.ExportAsync(request);
            _ = RecordInLibraryAsync(result, pages.Select(p => p.Page.FilePath).ToList(), request);
            return Describe(result, request);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not write to {Folder}", request.OutputFolder);
            return new SaveOutcome(InfoBarSeverity.Error, "Could not save", $"ScanPilot cannot write to “{request.OutputFolder}”. Pick another folder or close the file if it is open in another program.", null, null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Export failed");
            return new SaveOutcome(InfoBarSeverity.Error, "Could not save", "Something went wrong while saving. Details were written to the log file.", null, null);
        }
    }

    /// <summary>
    /// Remembers the saved files in the Library with a thumbnail, and makes them searchable by their
    /// text (reusing the OCR from a searchable PDF, or reading it in the background).
    /// </summary>
    private async Task RecordInLibraryAsync(ExportResult result, IReadOnlyList<string> pageImages, ExportRequest request)
    {
        try
        {
            // One file for PDF (all pages), or one file per page for JPG/PNG.
            var groups = result.Files.Count == 1
                ? [(File: result.Files[0], Images: pageImages)]
                : result.Files.Select((f, i) => (File: f, Images: (IReadOnlyList<string>)[pageImages[Math.Min(i, pageImages.Count - 1)]])).ToList();

            foreach (var (file, images) in groups)
            {
                var thumbnail = await Task.Run(() => MakeThumbnail(images[0]));
                var known = request.Ocr is { } o && images.Count == pageImages.Count
                    ? string.Join(Environment.NewLine, o.Where(t => t is not null).Select(t => t!.Text))
                    : null;
                var id = await library.AddAsync(file.Path, images.Count, thumbnail, known);

                if (known is null && ocr.IsAvailable)
                {
                    var text = new List<string>();
                    foreach (var image in images)
                    {
                        text.Add((await ocr.RecognizeAsync(image)).Text);
                    }

                    await library.SetTextAsync(id, string.Join(Environment.NewLine, text));
                }
            }
        }
        catch (Exception ex)
        {
            // The file is saved; the library is a convenience.
            logger.LogWarning(ex, "Could not add saved files to the library");
        }
    }

    private string MakeThumbnail(string imagePath)
    {
        Directory.CreateDirectory(paths.ThumbnailsFolder);
        var target = Path.Combine(paths.ThumbnailsFolder, Guid.NewGuid().ToString("N") + ".png");
        using var image = ScanPilot.Imaging.ImageOps.Load(imagePath);
        using var small = ScanPilot.Imaging.ImageOps.Scale(image, Math.Min(1.0, 240.0 / Math.Max(image.Width, image.Height)));
        ScanPilot.Imaging.ImageOps.SavePng(small, target, 96);
        return target;
    }

    private static SaveOutcome Describe(ExportResult result, ExportRequest request)
    {
        var first = result.Files[0];
        var names = result.Files.Count == 1
            ? Path.GetFileName(first.Path)
            : $"{result.Files.Count} files ({Path.GetFileName(first.Path)} …)";
        var size = FileSizeRule.FormatBytes(result.Files.Count == 1 ? first.Bytes : result.Files.Max(f => f.Bytes));
        var sizeText = result.Files.Count == 1 ? size : $"largest {size}";
        var dims = $"{first.WidthPixels}×{first.HeightPixels} px, {first.Dpi} dpi";

        if (!result.FitsTarget && request.Size.MaxBytes is { } max)
        {
            return new SaveOutcome(
                InfoBarSeverity.Warning,
                "Saved, but bigger than the limit",
                $"{names} · {sizeText} (limit {FileSizeRule.FormatBytes(max)}). Try cropping tighter, a smaller pixel size, or grayscale.",
                request.OutputFolder,
                first.Path);
        }

        var quality = result.JpegQuality is { } q && request.Size.Mode == SizeMode.TargetSize ? $" · quality {q}%" : "";
        return new SaveOutcome(InfoBarSeverity.Success, "Saved", $"{names} · {sizeText} · {dims}{quality}", request.OutputFolder, first.Path);
    }
}
