using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ScanPilot.Core.Presets;

namespace ScanPilot.App.ViewModels;

/// <summary>The Presets page: see all presets, rename or delete your own.</summary>
public sealed partial class PresetsViewModel : ObservableObject
{
    private readonly IPresetService _presets;

    public PresetsViewModel(IPresetService presets)
    {
        _presets = presets;
        Reload();
        presets.Changed += (_, _) => Reload();
    }

    public ObservableCollection<ScanPreset> BuiltIn { get; } = [];

    public ObservableCollection<ScanPreset> Custom { get; } = [];

    public bool HasCustom => Custom.Count > 0;

    public bool HasNoCustom => Custom.Count == 0;

    public void Rename(ScanPreset preset, string name) => _presets.Rename(preset.Id, name);

    public void Delete(ScanPreset preset) => _presets.Delete(preset.Id);

    private void Reload()
    {
        BuiltIn.Clear();
        Custom.Clear();
        foreach (var preset in _presets.All)
        {
            (preset.IsBuiltIn ? BuiltIn : Custom).Add(preset);
        }

        OnPropertyChanged(nameof(HasCustom));
        OnPropertyChanged(nameof(HasNoCustom));
    }
}
