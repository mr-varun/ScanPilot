using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using ScanPilot.Core.Scanning;

namespace ScanPilot.Drivers.Escl;

/// <summary>What an eSCL scanner reports about itself.</summary>
public sealed record EsclCapabilities(
    string MakeAndModel,
    IReadOnlyList<int> Resolutions,
    IReadOnlyList<ColorMode> ColorModes,
    bool HasPlaten,
    bool HasFeeder,
    bool HasDuplex,
    int MaxWidth300ths,
    int MaxHeight300ths);

/// <summary>
/// Minimal eSCL (AirScan / Mopria) client: capabilities, create a job, pull documents, delete the job.
/// Spec: Mopria eSCL; XML in the pwg + scan namespaces, sizes in 1/300 inch.
/// </summary>
public sealed class EsclClient(HttpClient http)
{
    internal static readonly XNamespace Pwg = "http://www.pwg.org/schemas/2010/12/sm";
    internal static readonly XNamespace Scan = "http://schemas.hp.com/imaging/escl/2011/05/03";

    /// <param name="baseUri">e.g. http://192.168.1.20:80/eSCL/ (with trailing slash).</param>
    public async Task<EsclCapabilities> GetCapabilitiesAsync(Uri baseUri, CancellationToken ct)
    {
        using var response = await http.GetAsync(new Uri(baseUri, "ScannerCapabilities"), ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var xml = XDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return ParseCapabilities(xml);
    }

    internal static EsclCapabilities ParseCapabilities(XDocument xml)
    {
        var root = xml.Root ?? throw new InvalidDataException("Empty scanner capabilities.");
        IEnumerable<XElement> All(string localName) => root.Descendants().Where(e => e.Name.LocalName == localName);

        var model = All("MakeAndModel").FirstOrDefault()?.Value.Trim();
        var resolutions = All("DiscreteResolution")
            .Select(r => r.Elements().FirstOrDefault(e => e.Name.LocalName == "XResolution")?.Value)
            .Select(v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dpi) ? dpi : 0)
            .Where(d => d > 0)
            .Distinct()
            .Order()
            .ToList();

        // Some scanners give a range instead of a list.
        if (resolutions.Count == 0 && All("XResolutionRange").FirstOrDefault() is { } range)
        {
            var min = IntOf(range, "Min") ?? 75;
            var max = IntOf(range, "Max") ?? 600;
            resolutions = new[] { 75, 100, 150, 200, 300, 600, 1200 }.Where(d => d >= min && d <= max).ToList();
        }

        var colors = All("ColorMode")
            .Select(e => e.Value.Trim())
            .Select(v => v switch
            {
                "RGB24" or "RGB48" => ColorMode.Color,
                "Grayscale8" or "Grayscale16" => ColorMode.Grayscale,
                "BlackAndWhite1" => ColorMode.BlackWhite,
                _ => (ColorMode?)null,
            })
            .OfType<ColorMode>()
            .Distinct()
            .ToList();

        var platen = All("PlatenInputCaps").FirstOrDefault();
        var adf = All("AdfSimplexInputCaps").FirstOrDefault();
        var duplex = All("AdfDuplexInputCaps").Any();
        var caps = platen ?? adf;

        return new EsclCapabilities(
            string.IsNullOrWhiteSpace(model) ? "Network scanner" : model,
            resolutions.Count > 0 ? resolutions : [150, 300, 600],
            colors.Count > 0 ? colors : [ColorMode.Color, ColorMode.Grayscale],
            platen is not null,
            adf is not null,
            duplex,
            caps is null ? 2550 : IntOf(caps, "MaxWidth") ?? 2550,
            caps is null ? 3508 : IntOf(caps, "MaxHeight") ?? 3508);
    }

    /// <returns>The job URL (from the Location header).</returns>
    public async Task<Uri> CreateJobAsync(Uri baseUri, ScanSettings settings, EsclCapabilities caps, CancellationToken ct)
    {
        var body = BuildScanSettings(settings, caps).ToString(SaveOptions.DisableFormatting);
        using var content = new StringContent("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + body, Encoding.UTF8, "text/xml");
        using var response = await http.PostAsync(new Uri(baseUri, "ScanJobs"), content, ct).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.ServiceUnavailable || response.StatusCode == HttpStatusCode.Conflict)
        {
            throw new ScannerException("The network scanner is busy (maybe printing, copying or scanning for someone else). Wait a moment and try again.");
        }

        if (response.StatusCode != HttpStatusCode.Created || response.Headers.Location is null)
        {
            throw new ScannerException($"The network scanner refused the scan ({(int)response.StatusCode}). Try another resolution or color mode.");
        }

        var location = response.Headers.Location;
        return location.IsAbsoluteUri ? location : new Uri(baseUri, location);
    }

    /// <summary>Next page of the job, or null when there are no more (HTTP 404).</summary>
    public async Task<byte[]?> NextDocumentAsync(Uri jobUri, CancellationToken ct)
    {
        var next = new Uri(jobUri.ToString().TrimEnd('/') + "/NextDocument");
        for (var attempt = 0; ; attempt++)
        {
            using var response = await http.GetAsync(next, ct).ConfigureAwait(false);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                    return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                case HttpStatusCode.NotFound or HttpStatusCode.Gone:
                    return null;
                case HttpStatusCode.ServiceUnavailable when attempt < 20:
                    await Task.Delay(500, ct).ConfigureAwait(false); // still scanning / warming up
                    continue;
                case HttpStatusCode.Conflict:
                    throw new ScannerException("The network scanner reports a paper problem (jam, empty feeder or open cover). Check it and try again.");
                default:
                    throw new ScannerException($"The network scanner stopped the scan ({(int)response.StatusCode}). Check its display, then try again.");
            }
        }
    }

    public async Task DeleteJobAsync(Uri jobUri)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var _ = await http.DeleteAsync(jobUri, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // Best effort: the scanner forgets old jobs by itself.
        }
    }

    internal static XElement BuildScanSettings(ScanSettings settings, EsclCapabilities caps)
    {
        var feeder = settings.Source != PaperSource.Flatbed && caps.HasFeeder;
        var width = Math.Min(caps.MaxWidth300ths, (int)Math.Round(settings.PageSize.WidthMm / 25.4 * 300));
        var height = Math.Min(caps.MaxHeight300ths, (int)Math.Round(settings.PageSize.HeightMm / 25.4 * 300));
        var dpi = caps.Resolutions.OrderBy(r => Math.Abs(r - settings.Dpi)).First();
        var color = settings.ColorMode switch
        {
            ColorMode.Color => "RGB24",
            ColorMode.BlackWhite when caps.ColorModes.Contains(ColorMode.BlackWhite) => "BlackAndWhite1",
            _ => "Grayscale8",
        };

        var root = new XElement(
            Scan + "ScanSettings",
            new XAttribute(XNamespace.Xmlns + "scan", Scan),
            new XAttribute(XNamespace.Xmlns + "pwg", Pwg),
            new XElement(Pwg + "Version", "2.0"),
            new XElement(
                Pwg + "ScanRegions",
                new XElement(
                    Pwg + "ScanRegion",
                    new XElement(Pwg + "ContentRegionUnits", "escl:ThreeHundredthsOfInches"),
                    new XElement(Pwg + "XOffset", 0),
                    new XElement(Pwg + "YOffset", 0),
                    new XElement(Pwg + "Width", width),
                    new XElement(Pwg + "Height", height))),
            new XElement(Pwg + "DocumentFormat", "image/jpeg"),
            new XElement(Scan + "DocumentFormatExt", "image/jpeg"),
            new XElement(Pwg + "InputSource", feeder ? "Feeder" : "Platen"),
            new XElement(Scan + "ColorMode", color),
            new XElement(Scan + "XResolution", dpi),
            new XElement(Scan + "YResolution", dpi));
        if (feeder)
        {
            root.Add(new XElement(Scan + "Duplex", settings.Source == PaperSource.FeederDuplex && caps.HasDuplex ? "true" : "false"));
        }

        return root;
    }

    private static int? IntOf(XElement parent, string localName) =>
        parent.Descendants().FirstOrDefault(e => e.Name.LocalName == localName) is { } e
        && int.TryParse(e.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : null;
}
