using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ScanPilot.App.ViewModels;
using ScanPilot.Core.Scanning;

namespace ScanPilot.App.Services;

/// <summary>The pages currently being worked on, shared by the Scan and Editor pages.</summary>
public sealed partial class DocumentWorkspace : ObservableObject
{
    private readonly IScanSessionStore _sessions;
    private ScanSession? _session;

    public DocumentWorkspace(IScanSessionStore sessions)
    {
        _sessions = sessions;
        Pages.CollectionChanged += (_, _) =>
        {
            // Keeps numbers right after delete or drag-to-reorder.
            for (var i = 0; i < Pages.Count; i++)
            {
                Pages[i].Number = i + 1;
            }

            if (Current is not null && !Pages.Contains(Current))
            {
                Current = Pages.FirstOrDefault();
            }

            OnPropertyChanged(nameof(HasPages));
            OnPropertyChanged(nameof(PageCountText));
        };
    }

    public ObservableCollection<PageItem> Pages { get; } = [];

    public ScanSession Session => _session ??= _sessions.CreateSession();

    public bool HasPages => Pages.Count > 0;

    public string PageCountText => Pages.Count == 1 ? "1 page" : $"{Pages.Count} pages";

    /// <summary>Preset used for the latest scan; the Save dialog starts from its output settings.</summary>
    public ScanPilot.Core.Presets.ScanPreset? LastPreset { get; set; }

    /// <summary>The page open in the editor.</summary>
    [ObservableProperty]
    public partial PageItem? Current { get; set; }

    public PageItem Add(ScannedPage page)
    {
        var item = new PageItem(page, Pages.Count + 1);
        Pages.Add(item);
        return item;
    }

    public void Remove(PageItem item) => Pages.Remove(item);

    public void Clear()
    {
        Pages.Clear();
        Current = null;
        if (_session is not null)
        {
            _sessions.DeleteSession(_session);
            _session = null;
        }
    }
}
