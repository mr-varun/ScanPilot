using Microsoft.Extensions.Logging;
using Windows.Devices.Enumeration;

namespace ScanPilot.Drivers.Escl;

/// <summary>A scanner found on the network (or typed in by the user).</summary>
public sealed record EsclEndpoint(string Name, Uri BaseUri);

public interface IEsclDiscovery
{
    Task<IReadOnlyList<EsclEndpoint>> FindAsync(CancellationToken ct);
}

/// <summary>
/// Finds "_uscan._tcp" (eSCL) services with Windows' own DNS-SD (Bonjour/mDNS) support, so no
/// extra library or service is needed.
/// </summary>
public sealed class DnssdEsclDiscovery(ILogger<DnssdEsclDiscovery> logger) : IEsclDiscovery
{
    private const string Aqs =
        "System.Devices.AepService.ProtocolId:={4526e8c1-8aac-4153-9b16-55e86ada0e54} AND " +
        "System.Devices.Dnssd.Domain:=\"local\" AND System.Devices.Dnssd.ServiceName:=\"_uscan._tcp\"";

    private static readonly string[] Properties =
    [
        "System.Devices.Dnssd.HostName",
        "System.Devices.Dnssd.PortNumber",
        "System.Devices.Dnssd.TextAttributes",
        "System.Devices.Dnssd.InstanceName",
        "System.Devices.IpAddress",
    ];

    /// <summary>mDNS answers arrive within a second or two; Windows would keep listening much longer.</summary>
    private static readonly TimeSpan ListenTime = TimeSpan.FromSeconds(3);

    public async Task<IReadOnlyList<EsclEndpoint>> FindAsync(CancellationToken ct)
    {
        var found = new List<EsclEndpoint>();
        var gate = new object();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        DeviceWatcher? watcher = null;
        try
        {
            watcher = DeviceInformation.CreateWatcher(Aqs, Properties, DeviceInformationKind.AssociationEndpointService);
            watcher.Added += (_, device) =>
            {
                if (ToEndpoint(device.Properties, device.Name) is { } endpoint)
                {
                    lock (gate)
                    {
                        if (found.All(f => f.BaseUri != endpoint.BaseUri))
                        {
                            found.Add(endpoint);
                        }
                    }
                }
            };
            watcher.EnumerationCompleted += (_, _) => completed.TrySetResult();
            watcher.Stopped += (_, _) => completed.TrySetResult();
            watcher.Start();

            await Task.WhenAny(completed.Task, Task.Delay(ListenTime, ct)).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "eSCL discovery failed");
        }
        finally
        {
            if (watcher?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                watcher.Stop();
            }
        }

        lock (gate)
        {
            logger.LogInformation("eSCL discovery found {Count} network scanner(s)", found.Count);
            return found.ToList();
        }
    }

    internal static EsclEndpoint? ToEndpoint(IReadOnlyDictionary<string, object> props, string fallbackName)
    {
        var host = (props.GetValueOrDefault("System.Devices.IpAddress") as string[])?.FirstOrDefault()
            ?? (props.GetValueOrDefault("System.Devices.Dnssd.HostName") as string)?.TrimEnd('.');
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        var port = props.GetValueOrDefault("System.Devices.Dnssd.PortNumber") is ushort p ? p : (ushort)80;
        var txt = props.GetValueOrDefault("System.Devices.Dnssd.TextAttributes") as string[] ?? [];
        var rs = TxtValue(txt, "rs") ?? "eSCL";
        var name = TxtValue(txt, "ty")
            ?? props.GetValueOrDefault("System.Devices.Dnssd.InstanceName") as string
            ?? fallbackName;

        if (host.Contains(':') && !host.StartsWith('['))
        {
            host = $"[{host}]"; // IPv6
        }

        return new EsclEndpoint(name, EsclUri.Build($"http://{host}:{port}", rs));
    }

    private static string? TxtValue(string[] txt, string key) =>
        txt.Select(t => t.Split('=', 2))
            .Where(kv => kv.Length == 2 && kv[0].Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv[1].Trim().Trim('/'))
            .FirstOrDefault(v => v.Length > 0);
}

public static class EsclUri
{
    public static Uri Build(string hostAndScheme, string resourcePath) =>
        new($"{hostAndScheme.TrimEnd('/')}/{resourcePath.Trim('/')}/");

    /// <summary>
    /// Accepts what people type: "192.168.1.20", "192.168.1.20:8080", "http://printer.local/eSCL".
    /// Returns null when it cannot be a scanner address.
    /// </summary>
    public static Uri? FromUserInput(string text)
    {
        var value = text.Trim();
        if (value.Length == 0)
        {
            return null;
        }

        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "http://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host))
        {
            return null;
        }

        var path = uri.AbsolutePath.Trim('/');
        return Build($"{uri.Scheme}://{uri.Authority}", path.Length == 0 ? "eSCL" : path);
    }
}
