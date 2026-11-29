using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using ScanPilot.Core.Scanning;
using ScanPilot.Imaging;
using static ScanPilot.Drivers.Wia.WiaConstants;

namespace ScanPilot.Drivers.Wia;

/// <summary>
/// Windows Image Acquisition (WIA 2.0) via the WIA Automation library that ships with Windows 10/11.
/// Covers nearly every USB and network scanner that has a Windows driver.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WiaScannerDriver(ILogger<WiaScannerDriver> logger) : IScannerDriver, IDisposable
{
    internal const string IdPrefix = "wia:";

    /// <summary>Resolutions offered when the device reports a range instead of a list.</summary>
    internal static readonly int[] StandardResolutions = [75, 100, 150, 200, 240, 300, 400, 600, 1200];

    private readonly StaWorker _sta = new("ScanPilot WIA");

    public ScannerKind Kind => ScannerKind.Wia;

    public Task<IReadOnlyList<ScannerInfo>> DiscoverAsync(CancellationToken cancellationToken = default) =>
        _sta.RunAsync<IReadOnlyList<ScannerInfo>>(
            () =>
            {
                var manager = CreateDeviceManager();
                var found = new List<ScannerInfo>();
                int count = manager.DeviceInfos.Count;
                for (var i = 1; i <= count; i++)
                {
                    var info = manager.DeviceInfos[i];
                    if ((int)info.Type != ScannerDeviceType)
                    {
                        continue;
                    }

                    string deviceId = info.DeviceID;
                    var nameProperty = WiaProperties.FindByName(info.Properties, "Name");
                    string name = nameProperty is null ? "Scanner" : (string)nameProperty.Value;
                    found.Add(new ScannerInfo(IdPrefix + deviceId, name, ScannerKind.Wia, ScannerCapabilities.CommonDefaults));
                }

                logger.LogInformation("WIA discovery found {Count} scanner(s)", found.Count);
                return found;
            },
            cancellationToken);

    public Task<ScannerCapabilities> GetCapabilitiesAsync(ScannerInfo scanner, CancellationToken cancellationToken = default) =>
        _sta.RunAsync(
            () => WithFriendlyErrors(scanner, () =>
            {
                var device = Connect(scanner);
                var item = device.Items[1];

                var sources = ReadSources(device);
                var resolutions = ReadResolutions(item);
                var colors = ReadColorModes(item);
                var caps = new ScannerCapabilities(resolutions, colors, sources);
                logger.LogInformation("WIA capabilities of {Scanner}: {@Caps}", scanner.Name, caps);
                return caps;
            }),
            cancellationToken);

    public async IAsyncEnumerable<ScannedPage> ScanAsync(
        ScannerInfo scanner,
        ScanSettings settings,
        ScanSession session,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // The STA thread produces pages; we hand each one to the UI as soon as it is on disk.
        var channel = Channel.CreateUnbounded<ScannedPage>();
        var job = _sta.RunAsync(
            () =>
            {
                try
                {
                    WithFriendlyErrors(scanner, () => Acquire(scanner, settings, session, channel.Writer, cancellationToken));
                }
                finally
                {
                    channel.Writer.TryComplete();
                }
            },
            cancellationToken);

        await foreach (var page in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return page;
        }

        await job.ConfigureAwait(false); // surfaces errors and cancellation
    }

    public void Dispose() => _sta.Dispose();

    private object? Acquire(ScannerInfo scanner, ScanSettings settings, ScanSession session, ChannelWriter<ScannedPage> output, CancellationToken ct)
    {
        var device = Connect(scanner);
        var useFeeder = settings.Source != PaperSource.Flatbed;
        var duplex = settings.Source == PaperSource.FeederDuplex;

        var select = useFeeder ? SelectFeeder | (duplex ? SelectDuplex : 0) : SelectFlatbed;
        if (!WiaProperties.TrySet(device.Properties, DocumentHandlingSelect, select) && useFeeder)
        {
            throw new ScannerException($"{scanner.Name} does not let ScanPilot use its document feeder. Try Flatbed instead.");
        }

        WiaProperties.TrySet(device.Properties, Pages, 1); // one page per transfer; we loop ourselves

        var item = device.Items[1];
        Configure(item, settings);

        var index = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();

            dynamic image;
            try
            {
                image = item.Transfer(FormatBmp);
            }
            catch (COMException ex) when (useFeeder && index > 0 && ex.HResult == WiaErrors.PaperEmpty)
            {
                break; // feeder is empty: normal end of a batch
            }

            index++;
            ScannedPage page = SavePage(image, session, settings, index, isBack: duplex && index % 2 == 0);
            logger.LogDebug("WIA page {Index}: {Width}x{Height}", index, page.WidthPixels, page.HeightPixels);
            output.TryWrite(page);

            if (!useFeeder)
            {
                break;
            }
        }

        return null;
    }

    private static ScannedPage SavePage(dynamic image, ScanSession session, ScanSettings settings, int index, bool isBack)
    {
        // WIA gives BMP; store as PNG (lossless, ~5–10× smaller) and gray when gray was asked for.
        var bmpPath = session.NewPagePath(".bmp");
        image.SaveFile(bmpPath);
        try
        {
            using var bitmap = settings.ColorMode == ColorMode.Color ? ImageOps.Load(bmpPath) : ImageOps.LoadGray(bmpPath);
            if (settings.ColorMode == ColorMode.BlackWhite)
            {
                ImageOps.Threshold(bitmap);
            }

            var pngPath = Path.ChangeExtension(bmpPath, ".png");
            ImageOps.SavePng(bitmap, pngPath, settings.Dpi);
            return new ScannedPage(index, pngPath, bitmap.Width, bitmap.Height, settings.Dpi, settings.ColorMode) { IsBackSide = isBack };
        }
        finally
        {
            File.Delete(bmpPath);
        }
    }

    private void Configure(dynamic item, ScanSettings settings)
    {
        var props = item.Properties;

        // Intent first: drivers reset depth/datatype (and sometimes resolution) when it changes.
        var intent = settings.ColorMode switch
        {
            ColorMode.Color => IntentColor,
            ColorMode.Grayscale => IntentGrayscale,
            _ => IntentText,
        };
        if (!WiaProperties.TrySet(props, CurrentIntent, intent))
        {
            var dataType = settings.ColorMode switch
            {
                ColorMode.Color => DataTypeColor,
                ColorMode.Grayscale => DataTypeGrayscale,
                _ => DataTypeThreshold,
            };
            WiaProperties.TrySet(props, DataType, dataType);
        }

        var resolutions = (WiaValueSet?)WiaProperties.ReadValueSet(props, HorizontalResolution);
        var dpi = resolutions?.Nearest(settings.Dpi) ?? settings.Dpi;
        WiaProperties.TrySet(props, HorizontalResolution, dpi);
        WiaProperties.TrySet(props, VerticalResolution, dpi);

        // Scan area in pixels at the chosen DPI, clamped to what the glass/feeder allows.
        WiaProperties.TrySet(props, HorizontalStart, 0);
        WiaProperties.TrySet(props, VerticalStart, 0);
        SetClamped(props, HorizontalExtent, settings.PageSize.WidthPixels(dpi));
        SetClamped(props, VerticalExtent, settings.PageSize.HeightPixels(dpi));

        if (settings.Brightness != 0 && (WiaValueSet?)WiaProperties.ReadValueSet(props, Brightness) is { } brightness)
        {
            WiaProperties.TrySet(props, Brightness, brightness.MapPercent(settings.Brightness));
        }

        if (settings.Contrast != 0 && (WiaValueSet?)WiaProperties.ReadValueSet(props, Contrast) is { } contrast)
        {
            WiaProperties.TrySet(props, Contrast, contrast.MapPercent(settings.Contrast));
        }
    }

    private static void SetClamped(dynamic props, int propertyId, int wanted)
    {
        var range = (WiaValueSet?)WiaProperties.ReadValueSet(props, propertyId);
        WiaProperties.TrySet(props, propertyId, range is null ? wanted : Math.Min(wanted, range.Max));
    }

    private static List<PaperSource> ReadSources(dynamic device)
    {
        var caps = (int?)WiaProperties.GetInt(device.Properties, DocumentHandlingCapabilities);
        var sources = new List<PaperSource>();
        if (caps is null || (caps & CapFlat) != 0)
        {
            sources.Add(PaperSource.Flatbed);
        }

        if (caps is { } c && (c & CapFeed) != 0)
        {
            sources.Add(PaperSource.Feeder);
            if ((c & CapDuplex) != 0)
            {
                sources.Add(PaperSource.FeederDuplex);
            }
        }

        if (sources.Count == 0)
        {
            sources.Add(PaperSource.Flatbed);
        }

        return sources;
    }

    internal static List<int> ResolutionsFrom(WiaValueSet? set)
    {
        if (set is null)
        {
            return [.. ScannerCapabilities.CommonDefaults.Resolutions];
        }

        var list = set.Values is { Count: > 0 } values
            ? values.Where(v => v >= 50).Distinct().Order().ToList()
            : StandardResolutions.Where(set.Allows).ToList();

        if (list.Count == 0)
        {
            list.Add(set.Nearest(300));
        }

        return list;
    }

    private static List<int> ReadResolutions(dynamic item) =>
        ResolutionsFrom((WiaValueSet?)WiaProperties.ReadValueSet(item.Properties, HorizontalResolution));

    private static List<ColorMode> ReadColorModes(dynamic item)
    {
        var dataTypes = (WiaValueSet?)WiaProperties.ReadValueSet(item.Properties, DataType);
        if (dataTypes?.Values is not { Count: > 1 } values)
        {
            return [ColorMode.Color, ColorMode.Grayscale, ColorMode.BlackWhite];
        }

        var modes = new List<ColorMode>();
        if (values.Contains(DataTypeColor))
        {
            modes.Add(ColorMode.Color);
        }

        if (values.Contains(DataTypeGrayscale))
        {
            modes.Add(ColorMode.Grayscale);
        }

        if (values.Contains(DataTypeThreshold))
        {
            modes.Add(ColorMode.BlackWhite);
        }

        return modes.Count > 0 ? modes : [ColorMode.Color, ColorMode.Grayscale, ColorMode.BlackWhite];
    }

    private static dynamic CreateDeviceManager()
    {
        var type = Type.GetTypeFromProgID("WIA.DeviceManager")
            ?? throw new ScannerException("Windows Image Acquisition is not available on this PC.");
        return Activator.CreateInstance(type)!;
    }

    private static dynamic Connect(ScannerInfo scanner)
    {
        var deviceId = scanner.Id.StartsWith(IdPrefix, StringComparison.Ordinal) ? scanner.Id[IdPrefix.Length..] : scanner.Id;
        var manager = CreateDeviceManager();
        int count = manager.DeviceInfos.Count;
        for (var i = 1; i <= count; i++)
        {
            var info = manager.DeviceInfos[i];
            if ((string)info.DeviceID == deviceId)
            {
                return info.Connect();
            }
        }

        throw new ScannerException($"{scanner.Name} is no longer connected. Check the cable or Wi-Fi, then press Refresh.");
    }

    private T WithFriendlyErrors<T>(ScannerInfo scanner, Func<T> action)
    {
        try
        {
            return action();
        }
        catch (COMException ex)
        {
            logger.LogWarning(ex, "WIA error 0x{HResult:X8} on {Scanner}", ex.HResult, scanner.Name);
            throw new ScannerException(WiaErrors.ToUserMessage(ex.HResult, scanner.Name), ex);
        }
    }
}
