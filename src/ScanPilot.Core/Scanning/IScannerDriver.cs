namespace ScanPilot.Core.Scanning;

/// <summary>
/// A scanner backend (WIA, TWAIN, eSCL, virtual, ...). Every backend exposes the same
/// surface so the UI never needs to know which one is in use.
/// </summary>
public interface IScannerDriver
{
    ScannerKind Kind { get; }

    /// <summary>Lists devices quickly. Capabilities may be defaults; call <see cref="GetCapabilitiesAsync"/> for real ones.</summary>
    Task<IReadOnlyList<ScannerInfo>> DiscoverAsync(CancellationToken cancellationToken = default);

    /// <summary>Talks to the device to learn what it really supports (may wake it up, so it is done on selection).</summary>
    Task<ScannerCapabilities> GetCapabilitiesAsync(ScannerInfo scanner, CancellationToken cancellationToken = default);

    /// <summary>
    /// Acquires pages one by one. Each page is written into <paramref name="session"/>'s folder
    /// before it is yielded, so large batches never accumulate in memory.
    /// </summary>
    IAsyncEnumerable<ScannedPage> ScanAsync(
        ScannerInfo scanner,
        ScanSettings settings,
        ScanSession session,
        CancellationToken cancellationToken = default);
}

/// <summary>Thrown by drivers with a message that is safe and helpful to show to users.</summary>
public sealed class ScannerException(string userMessage, Exception? inner = null)
    : Exception(userMessage, inner);
