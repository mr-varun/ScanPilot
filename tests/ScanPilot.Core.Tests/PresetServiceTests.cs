using Microsoft.Extensions.Logging.Abstractions;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;
using ScanPilot.Core.Settings;

namespace ScanPilot.Core.Tests;

public sealed class PresetServiceTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private JsonSettingsService NewSettings() => new(_temp.Paths, NullLogger<JsonSettingsService>.Instance);

    [Fact]
    public void Custom_preset_keeps_scan_and_save_choices_across_restarts()
    {
        var output = new SaveOptions
        {
            Format = OutputFormat.Jpeg,
            SizeMode = SizeMode.TargetSize,
            TargetKb = 200,
            UseExactPixelSize = true,
            ExactWidth = 350,
            ExactHeight = 450,
            FileNameTemplate = "Aadhaar_{counter}",
        };
        var scan = new ScanSettings { Dpi = 300, ColorMode = ColorMode.Color, PageSize = PageSize.IdCard, UseDriverDialog = true };

        var added = new PresetService(NewSettings()).Add("  Aadhaar card  ", scan, output);

        var reloaded = new PresetService(NewSettings());
        var preset = reloaded.Find(added.Id)!;
        Assert.Equal("Aadhaar card", preset.Name);
        Assert.False(preset.IsBuiltIn);
        Assert.Equal(PageSize.IdCard, preset.Scan.PageSize);
        Assert.False(preset.Scan.UseDriverDialog); // presets never force the driver window
        Assert.Equal(output, preset.ToSaveOptions());
        Assert.Equal("Color JPG, 300 dpi, max 200 KB, 350×450 px", preset.Description);
        Assert.Equal(BuiltInPresets.All.Count + 1, reloaded.All.Count);
        Assert.Equal(added.Id, reloaded.All[^1].Id); // built-ins first
    }

    [Fact]
    public void Rename_and_delete()
    {
        var service = new PresetService(NewSettings());
        var preset = service.Add("A", new ScanSettings(), new SaveOptions());

        service.Rename(preset.Id, "B");
        Assert.Equal("B", service.Find(preset.Id)!.Name);

        service.Delete(preset.Id);
        Assert.Null(service.Find(preset.Id));
    }

    [Fact]
    public void Changed_fires_for_preset_edits_only()
    {
        var settings = NewSettings();
        var service = new PresetService(settings);
        var fired = 0;
        service.Changed += (_, _) => fired++;

        settings.Update(s => s with { Theme = AppTheme.Dark, LastScannerId = "x" });
        Assert.Equal(0, fired);

        service.Add("A", new ScanSettings(), new SaveOptions());
        Assert.Equal(1, fired);
    }

    [Fact]
    public void Built_in_preset_maps_to_save_defaults()
    {
        var options = BuiltInPresets.Receipt.ToSaveOptions();

        Assert.Equal(OutputFormat.Pdf, options.Format);
        Assert.Equal(SizeMode.TargetSize, options.SizeMode);
        Assert.Equal(300, options.TargetKb);
        Assert.False(options.UseExactPixelSize);
    }
}
