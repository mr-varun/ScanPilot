using Microsoft.Extensions.Logging.Abstractions;
using ScanPilot.Core;
using ScanPilot.Core.Scanning;

namespace ScanPilot.Core.Tests;

/// <summary>An isolated app-data root per test, deleted afterwards.</summary>
public sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Root = Path.Combine(Path.GetTempPath(), "ScanPilotTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Paths = new AppPaths(Root);
    }

    public string Root { get; }

    public AppPaths Paths { get; }

    public ScanSessionStore CreateSessionStore() => new(Paths, NullLogger<ScanSessionStore>.Instance);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
