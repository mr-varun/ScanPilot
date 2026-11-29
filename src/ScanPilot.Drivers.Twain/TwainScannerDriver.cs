using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using ScanPilot.Core.Scanning;
using ScanPilot.Imaging;
using ScanPilot.TwainProtocol;

namespace ScanPilot.Drivers.Twain;

public sealed record TwainDriverOptions
{
    /// <summary>Folder holding x86\ScanPilot.TwainWorker32.exe and x64\ScanPilot.TwainWorker64.exe.</summary>
    public string WorkerFolder { get; init; } = Path.Combine(AppContext.BaseDirectory, "twain");

    /// <summary>Extra environment for the helper (used by tests to switch on its fake mode).</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();

    public TimeSpan ListTimeout { get; init; } = TimeSpan.FromSeconds(20);

    public TimeSpan CapabilitiesTimeout { get; init; } = TimeSpan.FromSeconds(45);
}

/// <summary>
/// TWAIN scanners (including old 32-bit-only drivers) through out-of-process helpers.
/// Ids look like "twain:x86:Canon LiDE 110".
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TwainScannerDriver(TwainDriverOptions options, ILogger<TwainScannerDriver> logger) : IScannerDriver
{
    internal const string IdPrefix = "twain:";

    /// <summary>Resolutions offered when a source reports a long range.</summary>
    internal static readonly int[] StandardResolutions = [75, 100, 150, 200, 240, 300, 400, 600, 1200];

    public ScannerKind Kind => ScannerKind.Twain;

    /// <summary>Available helpers, 64-bit first (preferred when a source exists in both).</summary>
    internal IEnumerable<(string Arch, string Exe)> Workers()
    {
        var x64 = Path.Combine(options.WorkerFolder, "x64", "ScanPilot.TwainWorker64.exe");
        var x86 = Path.Combine(options.WorkerFolder, "x86", "ScanPilot.TwainWorker32.exe");
        if (File.Exists(x64) && Environment.Is64BitOperatingSystem)
        {
            yield return ("x64", x64);
        }

        if (File.Exists(x86))
        {
            yield return ("x86", x86);
        }
    }

    public async Task<IReadOnlyList<ScannerInfo>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        var workers = Workers().ToList();
        if (workers.Count == 0)
        {
            logger.LogWarning("No TWAIN helper found in {Folder}", options.WorkerFolder);
            return [];
        }

        var lists = await Task.WhenAll(workers.Select(w => ListAsync(w.Arch, w.Exe, cancellationToken))).ConfigureAwait(false);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ScannerInfo>();
        foreach (var (arch, name) in lists.SelectMany(l => l))
        {
            // "WIA-..." sources are Windows' TWAIN bridge to WIA devices; the WIA driver lists those already.
            if (name.StartsWith("WIA-", StringComparison.OrdinalIgnoreCase) || !seen.Add(name))
            {
                continue;
            }

            result.Add(new ScannerInfo($"{IdPrefix}{arch}:{name}", name, ScannerKind.Twain, ScannerCapabilities.CommonDefaults));
        }

        logger.LogInformation("TWAIN discovery found {Count} source(s)", result.Count);
        return result;
    }

    public async Task<ScannerCapabilities> GetCapabilitiesAsync(ScannerInfo scanner, CancellationToken cancellationToken = default)
    {
        var (client, sourceName) = ClientFor(scanner);
        var request = new TwainRequest { Command = TwainRequest.Caps, SourceName = sourceName };
        await foreach (var message in client.RunAsync(request, options.CapabilitiesTimeout, cancellationToken).ConfigureAwait(false))
        {
            switch (message.Type)
            {
                case TwainMessage.Error:
                    throw new ScannerException(message.Message ?? $"Could not read the settings of {scanner.Name}.");
                case TwainMessage.Capabilities:
                    return ToCapabilities(message);
            }
        }

        return scanner.Capabilities;
    }

    public async IAsyncEnumerable<ScannedPage> ScanAsync(
        ScannerInfo scanner,
        ScanSettings settings,
        ScanSession session,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var (client, sourceName) = ClientFor(scanner);
        var request = new TwainRequest
        {
            Command = TwainRequest.Scan,
            SourceName = sourceName,
            Dpi = settings.Dpi,
            ColorMode = settings.ColorMode.ToString(),
            PaperSource = settings.Source.ToString(),
            PageSize = settings.PageSize.Name,
            Brightness = settings.Brightness,
            Contrast = settings.Contrast,
            ShowDriverUi = settings.UseDriverDialog,
            OutputFolder = session.Folder,
        };

        string? error = null;
        var count = 0;
        await foreach (var message in client.RunAsync(request, timeout: null, cancellationToken).ConfigureAwait(false))
        {
            if (message.Type == TwainMessage.Error)
            {
                error ??= message.Message; // keep pages already scanned; report after the batch
                continue;
            }

            if (message.Type != TwainMessage.Page || message.Path is null)
            {
                continue;
            }

            count++;
            var page = await Task.Run(() => Import(message, settings, session, count), cancellationToken).ConfigureAwait(false);
            yield return page;
        }

        if (error is not null)
        {
            throw new ScannerException(error);
        }
    }

    /// <summary>Turns a long range of resolutions (e.g. 50–1200 in steps of 1) into the usual choices.</summary>
    internal static List<int> ResolutionsFrom(IReadOnlyList<int>? values)
    {
        if (values is not { Count: > 0 })
        {
            return [.. ScannerCapabilities.CommonDefaults.Resolutions];
        }

        if (values.Count <= 12)
        {
            return values.Where(v => v >= 50).Distinct().Order().ToList();
        }

        int min = values.Min(), max = values.Max();
        var list = StandardResolutions.Where(r => r >= min && r <= max).ToList();
        return list.Count > 0 ? list : [values.OrderBy(v => Math.Abs(v - 300)).First()];
    }

    internal static ScannerCapabilities ToCapabilities(TwainMessage message)
    {
        var colors = (message.ColorModes ?? [])
            .Select(c => Enum.TryParse<ColorMode>(c, out var mode) ? mode : (ColorMode?)null)
            .OfType<ColorMode>()
            .Distinct()
            .ToList();
        if (colors.Count == 0)
        {
            colors = [ColorMode.Color, ColorMode.Grayscale, ColorMode.BlackWhite];
        }

        var sources = new List<PaperSource>();
        if (message.Flatbed || !message.Feeder)
        {
            sources.Add(PaperSource.Flatbed);
        }

        if (message.Feeder)
        {
            sources.Add(PaperSource.Feeder);
            if (message.Duplex)
            {
                sources.Add(PaperSource.FeederDuplex);
            }
        }

        return new ScannerCapabilities(ResolutionsFrom(message.Resolutions), colors, sources);
    }

    private static ScannedPage Import(TwainMessage message, ScanSettings settings, ScanSession session, int index)
    {
        var dpi = message.Dpi > 0 ? message.Dpi : settings.Dpi;
        var png = session.NewPagePath(".png");
        var (width, height) = ImageOps.ImportScan(message.Path!, png, settings.ColorMode, dpi);
        return new ScannedPage(index, png, width, height, dpi, settings.ColorMode) { IsBackSide = message.BackSide };
    }

    private async Task<List<(string Arch, string Name)>> ListAsync(string arch, string exe, CancellationToken ct)
    {
        var names = new List<(string, string)>();
        try
        {
            var client = new TwainWorkerClient(exe, options.Environment, logger);
            await foreach (var message in client.RunAsync(new TwainRequest { Command = TwainRequest.List }, options.ListTimeout, ct).ConfigureAwait(false))
            {
                if (message.Type == TwainMessage.Source && !string.IsNullOrWhiteSpace(message.Name))
                {
                    names.Add((arch, message.Name));
                }
                else if (message.Type == TwainMessage.Error)
                {
                    logger.LogWarning("TWAIN {Arch} listing: {Message}", arch, message.Message);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "TWAIN {Arch} listing failed", arch);
        }

        return names;
    }

    private (TwainWorkerClient Client, string SourceName) ClientFor(ScannerInfo scanner)
    {
        // "twain:x86:Name with: colons" → arch "x86", name "Name with: colons"
        var rest = scanner.Id.StartsWith(IdPrefix, StringComparison.Ordinal) ? scanner.Id[IdPrefix.Length..] : scanner.Id;
        var colon = rest.IndexOf(':');
        var arch = colon > 0 ? rest[..colon] : "x86";
        var name = colon > 0 ? rest[(colon + 1)..] : rest;

        var worker = Workers().FirstOrDefault(w => w.Arch == arch);
        if (worker.Exe is null)
        {
            throw new ScannerException("ScanPilot's TWAIN helper is missing. Reinstalling ScanPilot should fix this.");
        }

        return (new TwainWorkerClient(worker.Exe, options.Environment, logger), name);
    }
}
