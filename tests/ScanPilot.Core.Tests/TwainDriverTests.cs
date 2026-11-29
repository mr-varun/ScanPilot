using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using ScanPilot.Core.Scanning;
using ScanPilot.Drivers.Twain;
using ScanPilot.TwainProtocol;
using SkiaSharp;

namespace ScanPilot.Core.Tests;

/// <summary>
/// Runs the real TWAIN helper executables (copied to twain\x86 and twain\x64 by the build) in their
/// fake mode, so process start-up, the JSON protocol, cancel and error handling are all exercised.
/// </summary>
public sealed class TwainDriverTests : IDisposable
{
    private const string FakeName = "ScanPilot Fake TWAIN";
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Both_helpers_are_deployed_next_to_the_tests()
    {
        var workers = Driver().Workers().Select(w => w.Arch).ToList();
        Assert.Contains("x86", workers);
        Assert.Contains("x64", workers);
    }

    [Fact]
    public async Task Discovery_lists_sources_once_and_hides_the_wia_bridge()
    {
        var devices = await Driver().DiscoverAsync(TestContext.Current.CancellationToken);

        // Both helpers report the fake source; the 64-bit one wins, "WIA-..." is dropped.
        var device = Assert.Single(devices);
        Assert.Equal(FakeName, device.Name);
        Assert.Equal($"twain:x64:{FakeName}", device.Id);
        Assert.Equal(ScannerKind.Twain, device.Kind);
        Assert.Equal($"{FakeName} (TWAIN)", device.DisplayName);
    }

    [Fact]
    public async Task Capabilities_come_from_the_source()
    {
        var caps = await Driver().GetCapabilitiesAsync(Device("x86"), TestContext.Current.CancellationToken);

        Assert.Equal([100, 150, 200, 300, 600], caps.Resolutions);
        Assert.True(caps.SupportsDuplex);
        Assert.Contains(ColorMode.BlackWhite, caps.ColorModes);
    }

    [Theory]
    [InlineData("x86")]
    [InlineData("x64")]
    public async Task Duplex_scan_streams_png_pages_and_removes_bitmaps(string arch)
    {
        var session = _temp.CreateSessionStore().CreateSession();
        var settings = new ScanSettings { Dpi = 200, ColorMode = ColorMode.Grayscale, Source = PaperSource.FeederDuplex };

        var pages = await ScanAllAsync(Driver(("SCANPILOT_TWAIN_FAKE_PAGES", "2")), Device(arch), settings, session);

        Assert.Equal(4, pages.Count);
        Assert.Equal([false, true, false, true], pages.Select(p => p.IsBackSide));
        Assert.All(pages, p =>
        {
            Assert.EndsWith(".png", p.FilePath);
            using var bitmap = SKBitmap.Decode(p.FilePath);
            Assert.Equal(SKColorType.Gray8, bitmap.ColorType);
            Assert.Equal((p.WidthPixels, p.HeightPixels), (bitmap.Width, bitmap.Height));
            Assert.Equal(200, p.Dpi);
        });
        Assert.Empty(Directory.GetFiles(session.Folder, "*.bmp"));
    }

    [Fact]
    public async Task Driver_error_becomes_a_friendly_scanner_exception()
    {
        var session = _temp.CreateSessionStore().CreateSession();
        var driver = Driver(("SCANPILOT_TWAIN_FAKE_ERROR", "PaperJam"));

        var ex = await Assert.ThrowsAsync<ScannerException>(() => ScanAllAsync(driver, Device("x86"), new ScanSettings(), session));

        Assert.Contains("PaperJam", ex.Message);
    }

    [Fact]
    public async Task Crashing_driver_does_not_crash_the_app()
    {
        var session = _temp.CreateSessionStore().CreateSession();
        var driver = Driver(("SCANPILOT_TWAIN_FAKE_CRASH", "1"));

        var ex = await Assert.ThrowsAsync<ScannerException>(() => ScanAllAsync(driver, Device("x86"), new ScanSettings(), session));

        Assert.Contains("stopped unexpectedly", ex.Message);
    }

    [Fact]
    public async Task Cancel_stops_the_helper_quickly_and_keeps_finished_pages()
    {
        var session = _temp.CreateSessionStore().CreateSession();
        var driver = Driver(("SCANPILOT_TWAIN_FAKE_PAGES", "20"), ("SCANPILOT_TWAIN_FAKE_DELAY_MS", "400"));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var settings = new ScanSettings { Dpi = 100, Source = PaperSource.Feeder };
        var received = new List<ScannedPage>();
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var page in driver.ScanAsync(Device("x86"), settings, session, cts.Token))
            {
                received.Add(page);
                cts.Cancel(); // stop after the first page
            }
        });

        Assert.NotEmpty(received);
        Assert.True(received.Count < 20);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task Real_twain_manager_on_this_pc_can_be_queried_without_errors()
    {
        // No fake mode: talks to the real twain_32.dll / TWAINDSM.dll if present.
        var driver = new TwainScannerDriver(new TwainDriverOptions { WorkerFolder = WorkerFolder }, NullLogger<TwainScannerDriver>.Instance);

        var devices = await driver.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.All(devices, d => Assert.False(d.Name.StartsWith("WIA-", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Long_resolution_ranges_become_standard_choices()
    {
        var range = Enumerable.Range(50, 1151).ToList(); // 50..1200 step 1
        Assert.Equal([75, 100, 150, 200, 240, 300, 400, 600, 1200], TwainScannerDriver.ResolutionsFrom(range));
        Assert.Equal([150, 300, 600], TwainScannerDriver.ResolutionsFrom([600, 300, 150]));
    }

    [Fact]
    public void Sheet_fed_scanner_has_no_flatbed()
    {
        var caps = TwainScannerDriver.ToCapabilities(new TwainMessage { Type = TwainMessage.Capabilities, Feeder = true, Flatbed = false });

        Assert.Equal([PaperSource.Feeder], caps.Sources);
        Assert.Equal(3, caps.ColorModes.Count); // unknown → offer all
    }

    private static string WorkerFolder => Path.Combine(AppContext.BaseDirectory, "twain");

    private static ScannerInfo Device(string arch) =>
        new($"twain:{arch}:{FakeName}", FakeName, ScannerKind.Twain, ScannerCapabilities.CommonDefaults);

    private static TwainScannerDriver Driver(params (string Key, string Value)[] extra)
    {
        var env = new Dictionary<string, string> { ["SCANPILOT_TWAIN_FAKE"] = "1", ["SCANPILOT_TWAIN_FAKE_DELAY_MS"] = "10" };
        foreach (var (key, value) in extra)
        {
            env[key] = value;
        }

        return new TwainScannerDriver(new TwainDriverOptions { WorkerFolder = WorkerFolder, Environment = env }, NullLogger<TwainScannerDriver>.Instance);
    }

    private static async Task<List<ScannedPage>> ScanAllAsync(TwainScannerDriver driver, ScannerInfo device, ScanSettings settings, ScanSession session)
    {
        var pages = new List<ScannedPage>();
        await foreach (var page in driver.ScanAsync(device, settings, session, TestContext.Current.CancellationToken))
        {
            pages.Add(page);
        }

        return pages;
    }
}
