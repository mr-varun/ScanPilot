using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using ScanPilot.Core.Scanning;
using ScanPilot.Core.Settings;
using ScanPilot.Imaging;

namespace ScanPilot.Drivers.Escl;

/// <summary>
/// Driverless network scanning (eSCL / AirScan / Mopria). Works with most Wi-Fi printer-scanners
/// without installing anything. Ids look like "escl:http://192.168.1.20:80/eSCL/".
/// </summary>
public sealed class EsclScannerDriver(
    HttpClient http,
    IEsclDiscovery discovery,
    ISettingsService settings,
    ILogger<EsclScannerDriver> logger) : IScannerDriver
{
    internal const string IdPrefix = "escl:";

    private readonly EsclClient _client = new(http);
    private readonly ConcurrentDictionary<Uri, EsclCapabilities> _capabilities = new();

    public ScannerKind Kind => ScannerKind.Escl;

    public async Task<IReadOnlyList<ScannerInfo>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        var endpoints = new List<EsclEndpoint>(await discovery.FindAsync(cancellationToken).ConfigureAwait(false));

        // Scanners the user typed in (for networks where discovery is blocked).
        var manual = settings.Current.ManualNetworkScanners
            .Select(EsclUri.FromUserInput)
            .OfType<Uri>()
            .Where(u => endpoints.All(e => e.BaseUri != u))
            .ToList();
        var named = await Task.WhenAll(manual.Select(u => NameManualAsync(u, cancellationToken))).ConfigureAwait(false);
        endpoints.AddRange(named);

        return endpoints
            .Select(e => new ScannerInfo(IdPrefix + e.BaseUri, e.Name, ScannerKind.Escl, ScannerCapabilities.CommonDefaults))
            .ToList();
    }

    public async Task<ScannerCapabilities> GetCapabilitiesAsync(ScannerInfo scanner, CancellationToken cancellationToken = default)
    {
        var caps = await CapabilitiesAsync(BaseUri(scanner), scanner, cancellationToken).ConfigureAwait(false);
        var sources = new List<PaperSource>();
        if (caps.HasPlaten || !caps.HasFeeder)
        {
            sources.Add(PaperSource.Flatbed);
        }

        if (caps.HasFeeder)
        {
            sources.Add(PaperSource.Feeder);
            if (caps.HasDuplex)
            {
                sources.Add(PaperSource.FeederDuplex);
            }
        }

        return new ScannerCapabilities(caps.Resolutions, caps.ColorModes, sources);
    }

    public async IAsyncEnumerable<ScannedPage> ScanAsync(
        ScannerInfo scanner,
        ScanSettings settings,
        ScanSession session,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var baseUri = BaseUri(scanner);
        var caps = await CapabilitiesAsync(baseUri, scanner, cancellationToken).ConfigureAwait(false);
        var job = await Guard(scanner, () => _client.CreateJobAsync(baseUri, settings, caps, cancellationToken)).ConfigureAwait(false);
        var duplex = settings.Source == PaperSource.FeederDuplex;
        var feeder = settings.Source != PaperSource.Flatbed;

        try
        {
            for (var index = 1; ; index++)
            {
                var bytes = await Guard(scanner, () => _client.NextDocumentAsync(job, cancellationToken)).ConfigureAwait(false);
                if (bytes is null)
                {
                    break;
                }

                var raw = session.NewPagePath(".jpg");
                await File.WriteAllBytesAsync(raw, bytes, cancellationToken).ConfigureAwait(false);
                var png = Path.ChangeExtension(raw, ".png");
                var dpi = settings.Dpi;
                var page = await Task.Run(() =>
                {
                    var (w, h) = ImageOps.ImportScan(raw, png, settings.ColorMode, dpi);
                    return new ScannedPage(index, png, w, h, dpi, settings.ColorMode) { IsBackSide = duplex && index % 2 == 0 };
                }, cancellationToken).ConfigureAwait(false);
                yield return page;

                if (!feeder)
                {
                    break; // the glass gives one page
                }
            }
        }
        finally
        {
            await _client.DeleteJobAsync(job).ConfigureAwait(false);
        }
    }

    private async Task<EsclEndpoint> NameManualAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            var caps = await _client.GetCapabilitiesAsync(uri, timeout.Token).ConfigureAwait(false);
            _capabilities[uri] = caps;
            return new EsclEndpoint(caps.MakeAndModel, uri);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Xml.XmlException or InvalidDataException)
        {
            logger.LogInformation("Manual network scanner {Uri} did not answer: {Message}", uri, ex.Message);
            return new EsclEndpoint($"Network scanner {uri.Host}", uri);
        }
    }

    private async Task<EsclCapabilities> CapabilitiesAsync(Uri baseUri, ScannerInfo scanner, CancellationToken ct)
    {
        if (_capabilities.TryGetValue(baseUri, out var cached))
        {
            return cached;
        }

        var caps = await Guard(scanner, () => _client.GetCapabilitiesAsync(baseUri, ct)).ConfigureAwait(false);
        _capabilities[baseUri] = caps;
        return caps;
    }

    private static async Task<T> Guard<T>(ScannerInfo scanner, Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new ScannerException($"{scanner.Name} is not answering on the network. Check it is on and connected to the same Wi-Fi/network as this PC, then press Refresh.", ex);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new ScannerException($"{scanner.Name} sent an answer ScanPilot does not understand. Try its WIA driver instead if it is listed.", ex);
        }
    }

    private static Uri BaseUri(ScannerInfo scanner) =>
        new(scanner.Id.StartsWith(IdPrefix, StringComparison.Ordinal) ? scanner.Id[IdPrefix.Length..] : scanner.Id);
}
