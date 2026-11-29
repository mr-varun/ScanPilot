using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using ScanPilot.Core;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;
using ScanPilot.Core.Settings;
using ScanPilot.Drivers.Escl;
using ScanPilot.Drivers.Twain;
using ScanPilot.Drivers.Virtual;
using ScanPilot.Drivers.Wia;
using ScanPilot.Export;
using ScanPilot.Imaging;

namespace ScanPilot.Cli;

/// <summary>
/// scanpilot-cli list | scanpilot-cli scan [options] — scanning from batch files, scripts and other programs,
/// with the same drivers, presets and file size control as the app.
/// </summary>
public static class CliApp
{
    public const int Ok = 0;
    public const int UsageError = 1;
    public const int ScanError = 2;
    public const int NothingScanned = 3;

    public const string Help = """
        ScanPilot command line

          scanpilot-cli list                   Show scanners (number, kind, name)
          scanpilot-cli presets                Show presets you can use with --preset
          scanpilot-cli scan [options]         Scan and save

        Scan options (all optional):
          --scanner <number|text>   Scanner from 'list' (default: the last one used in the app)
          --preset <id>             e.g. document, color-document, photo, receipt, id-card, or your own
          --dpi <n>                 Resolution, e.g. 300
          --color <color|gray|bw>
          --source <flatbed|feeder|duplex>
          --format <pdf|jpg|png>
          --max-kb <n>              Keep each file under this size
          --size <W>x<H>            Exact pixel size, e.g. 200x230 (online forms)
          --out <folder>            Where to save (default: the app's save folder)
          --name <template>         File name, tokens {date} {time} {counter}
          --remove-blank            Drop blank pages (duplex batches)
          --test                    Include the virtual test scanner

        Exit codes: 0 ok, 1 wrong options, 2 scanner/save problem, 3 nothing scanned.
        Example:  scanpilot-cli scan --preset receipt --source feeder --out D:\Scans
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, AppPaths paths, bool includeTestScanner, CancellationToken ct = default)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help" or "/?")
        {
            await output.WriteLineAsync(Help);
            return args.Length == 0 ? UsageError : Ok;
        }

        Options options;
        try
        {
            options = Options.Parse(args.Skip(1).ToArray());
        }
        catch (FormatException ex)
        {
            await error.WriteLineAsync(ex.Message);
            await error.WriteLineAsync("Run 'scanpilot-cli --help' to see the options.");
            return UsageError;
        }

        var settings = new JsonSettingsService(paths, NullLogger<JsonSettingsService>.Instance);
        var presets = new PresetService(settings);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        var scanners = BuildScannerService(settings, http, includeTestScanner || options.IncludeTest);

        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "list":
                    return await ListAsync(scanners, output, ct);
                case "presets":
                    foreach (var p in presets.All)
                    {
                        await output.WriteLineAsync($"{p.Id,-22} {p.Name} — {p.Description}");
                    }

                    return Ok;
                case "scan":
                    return await ScanAsync(options, scanners, settings, presets, paths, output, error, ct);
                default:
                    await error.WriteLineAsync($"Unknown command '{args[0]}'. Use list, presets or scan.");
                    return UsageError;
            }
        }
        catch (ScannerException ex)
        {
            await error.WriteLineAsync(ex.Message);
            return ScanError;
        }
        catch (IOException ex)
        {
            await error.WriteLineAsync("Could not save: " + ex.Message);
            return ScanError;
        }
    }

    private static async Task<int> ListAsync(IScannerService scanners, TextWriter output, CancellationToken ct)
    {
        var devices = await scanners.DiscoverAsync(ct);
        if (devices.Count == 0)
        {
            await output.WriteLineAsync("No scanners found. Check the scanner is on and connected.");
            return NothingScanned;
        }

        for (var i = 0; i < devices.Count; i++)
        {
            await output.WriteLineAsync($"{i + 1,2}  {devices[i].Kind,-7}  {devices[i].Name}");
        }

        return Ok;
    }

    private static async Task<int> ScanAsync(
        Options options,
        IScannerService scanners,
        ISettingsService settings,
        IPresetService presets,
        AppPaths paths,
        TextWriter output,
        TextWriter error,
        CancellationToken ct)
    {
        var preset = options.Preset is null ? null : presets.Find(options.Preset)
            ?? throw new ScannerException($"No preset called '{options.Preset}'. Run 'scanpilot-cli presets' to see them.");

        var devices = await scanners.DiscoverAsync(ct);
        var scanner = PickScanner(devices, options.Scanner, settings.Current.LastScannerId)
            ?? throw new ScannerException(devices.Count == 0
                ? "No scanners found. Check the scanner is on and connected."
                : $"No scanner matches '{options.Scanner}'. Run 'scanpilot-cli list'.");

        var scan = (preset?.Scan ?? new ScanSettings()) with
        {
            UseDriverDialog = false,
        };
        scan = scan with
        {
            Dpi = options.Dpi ?? scan.Dpi,
            ColorMode = options.Color ?? scan.ColorMode,
            Source = options.Source ?? scan.Source,
        };

        await error.WriteLineAsync($"Scanning on {scanner.DisplayName} ({scan.Dpi} dpi, {scan.ColorMode}, {scan.Source})…");
        var store = new ScanSessionStore(paths, NullLogger<ScanSessionStore>.Instance);
        var session = store.CreateSession();
        try
        {
            var pages = new List<ScannedPage>();
            await foreach (var page in scanners.ScanAsync(scanner, scan, session, ct))
            {
                pages.Add(page);
                await error.WriteLineAsync($"  page {pages.Count}");
            }

            if (options.RemoveBlank)
            {
                pages = pages.Where(p =>
                {
                    using var bitmap = ImageOps.Load(p.FilePath);
                    return !PageAnalysis.IsBlank(bitmap);
                }).ToList();
            }

            if (pages.Count == 0)
            {
                await error.WriteLineAsync("Nothing was scanned (empty feeder or only blank pages).");
                return NothingScanned;
            }

            var defaults = preset?.ToSaveOptions() ?? settings.Current.LastSave;
            var format = options.Format ?? defaults.Format;
            var rule = options.MaxKb is { } kb
                ? FileSizeRule.Target(kb * 1024L) with { KeepPixelSize = options.Size is not null }
                : preset?.Size ?? new FileSizeRule { Mode = defaults.SizeMode };

            var exact = options.Size ?? (preset?.ExactWidth is { } w && preset.ExactHeight is { } h ? new PixelSize(w, h) : null);
            var request = new ExportRequest
            {
                Pages = pages.Select(p => new ExportPage(p.FilePath, p.Dpi, p.ColorMode)).ToList(),
                Format = format,
                Size = rule,
                OutputFolder = options.Out ?? settings.Current.OutputFolder,
                FileNameTemplate = options.Name ?? preset?.FileNameTemplate ?? defaults.FileNameTemplate,
                ExactPixelSize = exact,
            };

            var result = await new ExportService(NullLogger<ExportService>.Instance).ExportAsync(request, ct);
            foreach (var file in result.Files)
            {
                await output.WriteLineAsync(file.Path); // stdout: just the saved paths, easy to use in scripts
            }

            if (!result.FitsTarget)
            {
                await error.WriteLineAsync("Warning: could not get under the size limit.");
            }

            return Ok;
        }
        finally
        {
            store.DeleteSession(session);
        }
    }

    internal static ScannerInfo? PickScanner(IReadOnlyList<ScannerInfo> devices, string? wanted, string? lastUsed)
    {
        if (string.IsNullOrWhiteSpace(wanted))
        {
            return devices.FirstOrDefault(d => d.Id == lastUsed) ?? devices.FirstOrDefault();
        }

        if (int.TryParse(wanted, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return number >= 1 && number <= devices.Count ? devices[number - 1] : null;
        }

        return devices.FirstOrDefault(d => d.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase));
    }

    private static ScannerService BuildScannerService(ISettingsService settings, HttpClient http, bool includeTest)
    {
        var drivers = new List<IScannerDriver>
        {
            new WiaScannerDriver(NullLogger<WiaScannerDriver>.Instance),
            new TwainScannerDriver(new TwainDriverOptions(), NullLogger<TwainScannerDriver>.Instance),
            new EsclScannerDriver(http, new DnssdEsclDiscovery(NullLogger<DnssdEsclDiscovery>.Instance), settings, NullLogger<EsclScannerDriver>.Instance),
        };
        if (includeTest)
        {
            drivers.Add(new VirtualScannerDriver(new VirtualScannerOptions { PageDelay = TimeSpan.Zero }));
        }

        return new ScannerService(drivers, NullLogger<ScannerService>.Instance);
    }

    internal sealed record Options
    {
        public string? Scanner { get; init; }
        public string? Preset { get; init; }
        public int? Dpi { get; init; }
        public ColorMode? Color { get; init; }
        public PaperSource? Source { get; init; }
        public OutputFormat? Format { get; init; }
        public int? MaxKb { get; init; }
        public PixelSize? Size { get; init; }
        public string? Out { get; init; }
        public string? Name { get; init; }
        public bool RemoveBlank { get; init; }
        public bool IncludeTest { get; init; }

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (var i = 0; i < args.Length; i++)
            {
                var key = args[i].ToLowerInvariant();
                string Value() => i + 1 < args.Length ? args[++i] : throw new FormatException($"'{key}' needs a value.");
                o = key switch
                {
                    "--scanner" => o with { Scanner = Value() },
                    "--preset" => o with { Preset = Value() },
                    "--dpi" => o with { Dpi = Number(key, Value(), 50, 4800) },
                    "--color" => o with { Color = Value().ToLowerInvariant() switch
                    {
                        "color" or "colour" => ColorMode.Color,
                        "gray" or "grey" or "grayscale" => ColorMode.Grayscale,
                        "bw" or "blackwhite" or "black-white" => ColorMode.BlackWhite,
                        var v => throw new FormatException($"--color must be color, gray or bw (not '{v}')."),
                    } },
                    "--source" => o with { Source = Value().ToLowerInvariant() switch
                    {
                        "flatbed" or "glass" => PaperSource.Flatbed,
                        "feeder" or "adf" => PaperSource.Feeder,
                        "duplex" => PaperSource.FeederDuplex,
                        var v => throw new FormatException($"--source must be flatbed, feeder or duplex (not '{v}')."),
                    } },
                    "--format" => o with { Format = Value().ToLowerInvariant() switch
                    {
                        "pdf" => OutputFormat.Pdf,
                        "jpg" or "jpeg" => OutputFormat.Jpeg,
                        "png" => OutputFormat.Png,
                        var v => throw new FormatException($"--format must be pdf, jpg or png (not '{v}')."),
                    } },
                    "--max-kb" => o with { MaxKb = Number(key, Value(), 1, 1_000_000) },
                    "--size" => o with { Size = ParseSize(Value()) },
                    "--out" => o with { Out = Value() },
                    "--name" => o with { Name = Value() },
                    "--remove-blank" => o with { RemoveBlank = true },
                    "--test" => o with { IncludeTest = true },
                    _ => throw new FormatException($"Unknown option '{args[i]}'."),
                };
            }

            return o;
        }

        private static int Number(string key, string value, int min, int max) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
                ? n
                : throw new FormatException($"{key} must be a number between {min} and {max}.");

        private static PixelSize ParseSize(string value)
        {
            var parts = value.ToLowerInvariant().Split('x');
            return parts.Length == 2
                && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h) && w > 0 && h > 0
                ? new PixelSize(w, h)
                : throw new FormatException("--size must look like 200x230.");
        }
    }
}
