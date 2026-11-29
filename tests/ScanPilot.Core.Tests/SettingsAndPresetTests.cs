using Microsoft.Extensions.Logging.Abstractions;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;
using ScanPilot.Core.Settings;

namespace ScanPilot.Core.Tests;

public sealed class SettingsAndPresetTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Settings_round_trip_through_disk()
    {
        var first = new JsonSettingsService(_temp.Paths, NullLogger<JsonSettingsService>.Instance);
        first.Update(s => s with { Theme = AppTheme.Dark, OutputFolder = @"D:\Scans" });

        var second = new JsonSettingsService(_temp.Paths, NullLogger<JsonSettingsService>.Instance);

        Assert.Equal(AppTheme.Dark, second.Current.Theme);
        Assert.Equal(@"D:\Scans", second.Current.OutputFolder);
    }

    [Fact]
    public void Corrupt_settings_file_falls_back_to_defaults()
    {
        File.WriteAllText(_temp.Paths.SettingsFile, "{ not json");

        var service = new JsonSettingsService(_temp.Paths, NullLogger<JsonSettingsService>.Instance);

        Assert.Equal(new AppSettings(), service.Current);
    }

    [Fact]
    public void Changed_event_fires_only_on_real_change()
    {
        var service = new JsonSettingsService(_temp.Paths, NullLogger<JsonSettingsService>.Instance);
        var fired = 0;
        service.Changed += (_, _) => fired++;

        service.Update(s => s);
        service.Update(s => s with { Theme = AppTheme.Light });

        Assert.Equal(1, fired);
    }

    [Fact]
    public void Built_in_presets_have_unique_ids()
    {
        var ids = BuiltInPresets.All.Select(p => p.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Contains(new AppSettings().DefaultPresetId, ids);
    }

    [Theory]
    [InlineData(SizeMode.Original, 100)]
    [InlineData(SizeMode.High, 90)]
    [InlineData(SizeMode.Balanced, 75)]
    [InlineData(SizeMode.Small, 55)]
    public void Size_modes_map_to_jpeg_quality(SizeMode mode, int quality) =>
        Assert.Equal(quality, new FileSizeRule { Mode = mode }.JpegQuality);

    [Fact]
    public void Target_size_rule_keeps_limit()
    {
        var rule = FileSizeRule.Target(200 * 1024);
        Assert.Equal(SizeMode.TargetSize, rule.Mode);
        Assert.Equal(204800, rule.MaxBytes);
    }

    [Theory]
    [InlineData(300, 2480, 3508)]
    [InlineData(150, 1240, 1754)]
    public void A4_pixel_size_is_correct(int dpi, int w, int h)
    {
        Assert.Equal(w, PageSize.A4.WidthPixels(dpi));
        Assert.Equal(h, PageSize.A4.HeightPixels(dpi));
    }

    [Fact]
    public void Session_store_creates_folder_and_unique_page_paths()
    {
        var session = _temp.CreateSessionStore().CreateSession();

        Assert.True(Directory.Exists(session.Folder));
        Assert.NotEqual(session.NewPagePath(), session.NewPagePath());
    }

    [Fact]
    public void Delete_session_removes_its_folder()
    {
        var store = _temp.CreateSessionStore();
        var session = store.CreateSession();
        File.WriteAllText(session.NewPagePath(), "x");

        store.DeleteSession(session);

        Assert.False(Directory.Exists(session.Folder));
    }

    [Fact]
    public void Old_sessions_are_cleaned_up()
    {
        var store = _temp.CreateSessionStore();
        var old = store.CreateSession();
        var fresh = store.CreateSession();
        Directory.SetLastWriteTimeUtc(old.Folder, DateTime.UtcNow.AddDays(-3));

        var removed = store.CleanupOldSessions(TimeSpan.FromDays(1));

        Assert.Equal(1, removed);
        Assert.False(Directory.Exists(old.Folder));
        Assert.True(Directory.Exists(fresh.Folder));
    }
}
