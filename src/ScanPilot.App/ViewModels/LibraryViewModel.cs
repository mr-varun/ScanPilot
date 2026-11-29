using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Media.Imaging;
using ScanPilot.Core.Presets;
using ScanPilot.Library;

namespace ScanPilot.App.ViewModels;

public sealed class LibraryItem(LibraryEntry entry)
{
    public LibraryEntry Entry { get; } = entry;

    public string Title => Entry.Title;

    public string Details =>
        $"{Entry.Created:d MMM yyyy, HH:mm} · {Entry.Format} · {(Entry.Pages == 1 ? "1 page" : $"{Entry.Pages} pages")} · {FileSizeRule.FormatBytes(Entry.Bytes)}"
        + (Entry.Exists ? "" : " · file moved or deleted");

    public BitmapImage? Thumbnail { get; } =
        entry.ThumbnailPath is { } t && File.Exists(t) ? new BitmapImage { DecodePixelWidth = 200, UriSource = new Uri(t) } : null;

    public bool Exists => Entry.Exists;
}

/// <summary>Everything saved with ScanPilot, searchable by file name and by the text inside the scans.</summary>
public sealed partial class LibraryViewModel(ILibraryService library, ILogger<LibraryViewModel> logger) : ObservableObject
{
    private CancellationTokenSource? _searchCts;

    public ObservableCollection<LibraryItem> Items { get; } = [];

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial int Count { get; private set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    public bool IsEmpty => Count == 0;

    partial void OnQueryChanged(string value) => _ = RefreshAsync(debounce: true);

    public async Task RefreshAsync(bool debounce = false)
    {
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            if (debounce)
            {
                await Task.Delay(200, cts.Token);
            }

            var results = await library.SearchAsync(Query, ct: cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            Items.Clear();
            foreach (var entry in results)
            {
                Items.Add(new LibraryItem(entry));
            }

            Count = Items.Count;
            Summary = string.IsNullOrWhiteSpace(Query)
                ? (Count == 1 ? "1 document" : $"{Count} documents")
                : (Count == 1 ? "1 match" : $"{Count} matches") + $" for \"{Query.Trim()}\"";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Library search failed");
            Summary = "The library could not be read. Details were written to the log file.";
        }
    }

    [RelayCommand]
    private void Open(LibraryItem item)
    {
        if (item.Exists)
        {
            Process.Start(new ProcessStartInfo(item.Entry.Path) { UseShellExecute = true });
        }
    }

    [RelayCommand]
    private void ShowInFolder(LibraryItem item)
    {
        var args = item.Exists ? $"/select,\"{item.Entry.Path}\"" : $"\"{Path.GetDirectoryName(item.Entry.Path)}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }

    [RelayCommand]
    private async Task RemoveAsync(LibraryItem item)
    {
        await library.RemoveAsync(item.Entry.Id);
        Items.Remove(item);
        Count = Items.Count;
    }
}
