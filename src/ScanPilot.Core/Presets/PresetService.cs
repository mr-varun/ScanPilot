using ScanPilot.Core.Scanning;
using ScanPilot.Core.Settings;

namespace ScanPilot.Core.Presets;

public interface IPresetService
{
    /// <summary>Built-in presets first, then the user's own.</summary>
    IReadOnlyList<ScanPreset> All { get; }

    event EventHandler? Changed;

    ScanPreset Add(string name, ScanSettings scan, SaveOptions output);

    void Rename(string id, string name);

    void Delete(string id);

    ScanPreset? Find(string id);
}

/// <summary>Custom presets are stored in the settings file next to the other preferences.</summary>
public sealed class PresetService : IPresetService
{
    private readonly ISettingsService _settings;

    public PresetService(ISettingsService settings)
    {
        _settings = settings;
        var known = settings.Current.CustomPresets;
        _settings.Changed += (_, s) =>
        {
            // Only preset edits matter, not every settings change (theme, last scanner, ...).
            if (!s.CustomPresets.SequenceEqual(known))
            {
                known = s.CustomPresets;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public event EventHandler? Changed;

    public IReadOnlyList<ScanPreset> All => [.. BuiltInPresets.All, .. _settings.Current.CustomPresets];

    public ScanPreset? Find(string id) => All.FirstOrDefault(p => p.Id == id);

    public ScanPreset Add(string name, ScanSettings scan, SaveOptions output)
    {
        var clean = string.IsNullOrWhiteSpace(name) ? "My preset" : name.Trim();
        var preset = new ScanPreset
        {
            Id = "custom-" + Guid.NewGuid().ToString("N")[..8],
            Name = clean,
            Description = Describe(scan, output),
            Glyph = "", // star
            Scan = scan with { UseDriverDialog = false },
            Format = output.Format,
            Size = new FileSizeRule
            {
                Mode = output.SizeMode,
                MaxBytes = output.SizeMode == SizeMode.TargetSize ? output.TargetKb * 1024L : null,
                KeepPixelSize = output.UseExactPixelSize,
            },
            ExactWidth = output.UseExactPixelSize ? output.ExactWidth : null,
            ExactHeight = output.UseExactPixelSize ? output.ExactHeight : null,
            FileNameTemplate = output.FileNameTemplate,
            IsBuiltIn = false,
        };
        _settings.Update(s => s with { CustomPresets = [.. s.CustomPresets, preset] });
        return preset;
    }

    public void Rename(string id, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        _settings.Update(s => s with
        {
            CustomPresets = s.CustomPresets.Select(p => p.Id == id ? p with { Name = name.Trim() } : p).ToList(),
        });
    }

    public void Delete(string id) =>
        _settings.Update(s => s with { CustomPresets = s.CustomPresets.Where(p => p.Id != id).ToList() });

    public static string Describe(ScanSettings scan, SaveOptions output)
    {
        var color = scan.ColorMode switch
        {
            ColorMode.Color => "Color",
            ColorMode.Grayscale => "Gray",
            _ => "B&W",
        };
        var format = output.Format switch
        {
            OutputFormat.Jpeg => "JPG",
            OutputFormat.Png => "PNG",
            OutputFormat.Tiff => "TIFF",
            _ => "PDF",
        };
        var size = output.SizeMode == SizeMode.TargetSize ? $", max {output.TargetKb} KB" : "";
        var pixels = output.UseExactPixelSize ? $", {output.ExactWidth}×{output.ExactHeight} px" : "";
        return $"{color} {format}, {scan.Dpi} dpi{size}{pixels}";
    }
}
