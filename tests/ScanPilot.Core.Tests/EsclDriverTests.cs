using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using ScanPilot.Core.Scanning;
using ScanPilot.Core.Settings;
using ScanPilot.Drivers.Escl;

namespace ScanPilot.Core.Tests;

public sealed class EsclDriverTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public void Dispose()
    {
        _http.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Manual_address_is_listed_with_the_scanners_own_name()
    {
        using var server = new FakeEsclServer();
        var driver = Driver(server, manual: [$"localhost:{server.Port}"]);

        var device = Assert.Single(await driver.DiscoverAsync(TestContext.Current.CancellationToken));

        Assert.Equal("HP OfficeJet Fake 9000", device.Name);
        Assert.Equal("HP OfficeJet Fake 9000 (network)", device.DisplayName);
        Assert.Equal(ScannerKind.Escl, device.Kind);
    }

    [Fact]
    public async Task Capabilities_are_read_from_the_scanner()
    {
        using var server = new FakeEsclServer();
        var driver = Driver(server);

        var caps = await driver.GetCapabilitiesAsync(Device(server), TestContext.Current.CancellationToken);

        Assert.Equal([100, 300, 600], caps.Resolutions);
        Assert.Equal([ColorMode.Color, ColorMode.Grayscale], caps.ColorModes);
        Assert.Equal([PaperSource.Flatbed, PaperSource.Feeder, PaperSource.FeederDuplex], caps.Sources);
    }

    [Fact]
    public async Task Flatbed_scan_sends_correct_settings_and_returns_one_page()
    {
        using var server = new FakeEsclServer();
        var settings = new ScanSettings { Dpi = 250, ColorMode = ColorMode.Grayscale, PageSize = PageSize.A4 };

        var pages = await ScanAllAsync(Driver(server), Device(server), settings);

        var page = Assert.Single(pages);
        Assert.EndsWith(".png", page.FilePath);
        Assert.True(File.Exists(page.FilePath));

        string Value(string name) => server.LastSettings!.Descendants().First(e => e.Name.LocalName == name).Value;
        Assert.Equal("Platen", Value("InputSource"));
        Assert.Equal("Grayscale8", Value("ColorMode"));
        Assert.Equal("300", Value("XResolution")); // nearest supported to 250
        Assert.Equal("2480", Value("Width"));      // A4 width in 1/300 in
        Assert.Equal("3508", Value("Height"));
        Assert.Equal(1, server.DeletedJobs);
    }

    [Fact]
    public async Task Duplex_feeder_scan_pulls_pages_until_the_scanner_says_done()
    {
        using var server = new FakeEsclServer(feederPages: 2);
        var settings = new ScanSettings { Dpi = 300, Source = PaperSource.FeederDuplex };

        var pages = await ScanAllAsync(Driver(server), Device(server), settings);

        Assert.Equal(4, pages.Count);
        Assert.Equal([false, true, false, true], pages.Select(p => p.IsBackSide));
        Assert.Equal("true", server.LastSettings!.Descendants().First(e => e.Name.LocalName == "Duplex").Value);
    }

    [Fact]
    public async Task Busy_scanner_gives_a_friendly_message()
    {
        using var server = new FakeEsclServer(busy: true);

        var ex = await Assert.ThrowsAsync<ScannerException>(() => ScanAllAsync(Driver(server), Device(server), new ScanSettings { Dpi = 300 }));

        Assert.Contains("busy", ex.Message);
    }

    [Fact]
    public async Task Offline_scanner_gives_a_friendly_message()
    {
        int port;
        using (var server = new FakeEsclServer())
        {
            port = server.Port;
        }

        var device = new ScannerInfo($"escl:http://localhost:{port}/eSCL/", "Gone", ScannerKind.Escl, ScannerCapabilities.CommonDefaults);
        var driver = new EsclScannerDriver(_http, new NoDiscovery(), Settings([]), NullLogger<EsclScannerDriver>.Instance);

        var ex = await Assert.ThrowsAsync<ScannerException>(() => driver.GetCapabilitiesAsync(device, TestContext.Current.CancellationToken));

        Assert.Contains("not answering", ex.Message);
    }

    [Theory]
    [InlineData("192.168.1.20", "http://192.168.1.20/eSCL/")]
    [InlineData("192.168.1.20:8080", "http://192.168.1.20:8080/eSCL/")]
    [InlineData("http://printer.local/eSCL", "http://printer.local/eSCL/")]
    [InlineData("https://10.0.0.5/scan/", "https://10.0.0.5/scan/")]
    [InlineData("  ", null)]
    [InlineData("ftp://x", null)]
    public void Typed_addresses_are_understood(string input, string? expected) =>
        Assert.Equal(expected, EsclUri.FromUserInput(input)?.ToString());

    [Fact]
    public void Dnssd_record_becomes_an_endpoint()
    {
        var props = new Dictionary<string, object>
        {
            ["System.Devices.IpAddress"] = new[] { "192.168.1.31" },
            ["System.Devices.Dnssd.PortNumber"] = (ushort)8080,
            ["System.Devices.Dnssd.TextAttributes"] = new[] { "txtvers=1", "rs=/eSCL", "ty=Canon MF640C" },
        };

        var endpoint = DnssdEsclDiscovery.ToEndpoint(props, "fallback")!;

        Assert.Equal("Canon MF640C", endpoint.Name);
        Assert.Equal("http://192.168.1.31:8080/eSCL/", endpoint.BaseUri.ToString());
    }

    [Fact]
    public void Range_resolutions_are_turned_into_choices()
    {
        var xml = XDocument.Parse("""
            <scan:ScannerCapabilities xmlns:scan="http://schemas.hp.com/imaging/escl/2011/05/03" xmlns:pwg="http://www.pwg.org/schemas/2010/12/sm">
              <scan:Platen><scan:PlatenInputCaps>
                <scan:SupportedResolutions><scan:XResolutionRange><scan:Min>75</scan:Min><scan:Max>600</scan:Max></scan:XResolutionRange></scan:SupportedResolutions>
              </scan:PlatenInputCaps></scan:Platen>
            </scan:ScannerCapabilities>
            """);

        var caps = EsclClient.ParseCapabilities(xml);

        Assert.Equal([75, 100, 150, 200, 300, 600], caps.Resolutions);
        Assert.True(caps.HasPlaten);
        Assert.False(caps.HasFeeder);
        Assert.Equal("Network scanner", caps.MakeAndModel);
    }

    private EsclScannerDriver Driver(FakeEsclServer server, IReadOnlyList<string>? manual = null) =>
        new(_http, new NoDiscovery(), Settings(manual ?? []), NullLogger<EsclScannerDriver>.Instance);

    private JsonSettingsService Settings(IReadOnlyList<string> manual)
    {
        var settings = new JsonSettingsService(_temp.Paths, NullLogger<JsonSettingsService>.Instance);
        settings.Update(s => s with { ManualNetworkScanners = manual });
        return settings;
    }

    private static ScannerInfo Device(FakeEsclServer server) =>
        new("escl:" + server.BaseUri, "Fake", ScannerKind.Escl, ScannerCapabilities.CommonDefaults);

    private async Task<List<ScannedPage>> ScanAllAsync(EsclScannerDriver driver, ScannerInfo device, ScanSettings settings)
    {
        var session = _temp.CreateSessionStore().CreateSession();
        var pages = new List<ScannedPage>();
        await foreach (var page in driver.ScanAsync(device, settings, session, TestContext.Current.CancellationToken))
        {
            pages.Add(page);
        }

        return pages;
    }

    private sealed class NoDiscovery : IEsclDiscovery
    {
        public Task<IReadOnlyList<EsclEndpoint>> FindAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<EsclEndpoint>>([]);
    }
}
