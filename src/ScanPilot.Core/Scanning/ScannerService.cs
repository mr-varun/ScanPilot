using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace ScanPilot.Core.Scanning;

public interface IScannerService
{
    /// <summary>Asks every registered driver for devices. A failing driver is logged and skipped.</summary>
    Task<IReadOnlyList<ScannerInfo>> DiscoverAsync(CancellationToken cancellationToken = default);

    /// <summary>Real capabilities of the device; falls back to <see cref="ScannerInfo.Capabilities"/> on failure.</summary>
    Task<ScannerCapabilities> GetCapabilitiesAsync(ScannerInfo scanner, CancellationToken cancellationToken = default);

    IAsyncEnumerable<ScannedPage> ScanAsync(
        ScannerInfo scanner,
        ScanSettings settings,
        ScanSession session,
        CancellationToken cancellationToken = default);
}

public sealed class ScannerService(IEnumerable<IScannerDriver> drivers, ILogger<ScannerService> logger) : IScannerService
{
    private readonly IReadOnlyList<IScannerDriver> _drivers = drivers.ToList();

    public async Task<IReadOnlyList<ScannerInfo>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        var tasks = _drivers.Select(d => DiscoverSafeAsync(d, cancellationToken));
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);

        // Real devices first, the virtual test scanner last.
        return results
            .SelectMany(r => r)
            .OrderBy(s => s.Kind == ScannerKind.Virtual)
            .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<ScannerCapabilities> GetCapabilitiesAsync(ScannerInfo scanner, CancellationToken cancellationToken = default)
    {
        try
        {
            return await DriverFor(scanner).GetCapabilitiesAsync(scanner, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not read capabilities of {Scanner}; using defaults", scanner.Name);
            return scanner.Capabilities;
        }
    }

    public async IAsyncEnumerable<ScannedPage> ScanAsync(
        ScannerInfo scanner,
        ScanSettings settings,
        ScanSession session,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var driver = DriverFor(scanner);

        logger.LogInformation("Scan started on {Scanner} ({Kind}) with {@Settings}", scanner.Name, scanner.Kind, settings);
        var count = 0;
        await foreach (var page in driver.ScanAsync(scanner, settings, session, cancellationToken).ConfigureAwait(false))
        {
            count++;
            yield return page;
        }

        logger.LogInformation("Scan finished on {Scanner}: {Count} page(s)", scanner.Name, count);
    }

    private IScannerDriver DriverFor(ScannerInfo scanner) =>
        _drivers.FirstOrDefault(d => d.Kind == scanner.Kind)
        ?? throw new ScannerException($"No driver is available for {scanner.Kind} scanners.");

    private async Task<IReadOnlyList<ScannerInfo>> DiscoverSafeAsync(IScannerDriver driver, CancellationToken ct)
    {
        try
        {
            return await driver.DiscoverAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Scanner discovery failed for {Kind} driver", driver.Kind);
            return [];
        }
    }
}
