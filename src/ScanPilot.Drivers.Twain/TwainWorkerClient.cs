using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using ScanPilot.Core.Scanning;
using ScanPilot.TwainProtocol;

namespace ScanPilot.Drivers.Twain;

/// <summary>Starts one TWAIN helper process for one request and streams its messages back.</summary>
internal sealed partial class TwainWorkerClient(string exePath, IReadOnlyDictionary<string, string> environment, ILogger logger)
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    private static readonly TimeSpan CancelGrace = TimeSpan.FromSeconds(5);

    public string ExePath { get; } = exePath;

    /// <param name="timeout">Null for scans (the user may be in the driver's own window for a long time).</param>
    public async IAsyncEnumerable<TwainMessage> RunAsync(
        TwainRequest request,
        TimeSpan? timeout,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var utf8 = new UTF8Encoding(false);
        var startInfo = new ProcessStartInfo(ExePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
            StandardInputEncoding = utf8,
            WorkingDirectory = Path.GetDirectoryName(ExePath)!,
        };
        foreach (var (key, value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = Process.Start(startInfo)
            ?? throw new ScannerException("ScanPilot could not start its TWAIN helper. Reinstalling ScanPilot may fix this.");

        // Lets the helper bring the scanner maker's window to the front.
        AllowSetForegroundWindow(process.Id);
        _ = PumpStandardErrorAsync(process);

        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request, Json)).ConfigureAwait(false);
        await process.StandardInput.FlushAsync(CancellationToken.None).ConfigureAwait(false);

        using var timeoutCts = timeout is { } t ? new CancellationTokenSource(t) : new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        using var registration = linked.Token.Register(() => RequestCancel(process));

        var sawDone = false;
        while (true)
        {
            // No token here: after a cancel we still want the pages the helper already finished.
            var line = await process.StandardOutput.ReadLineAsync(CancellationToken.None).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            var message = Parse(line);
            switch (message?.Type)
            {
                case null:
                    continue;
                case TwainMessage.Log:
                    logger.LogDebug("TWAIN helper: {Message}", message.Message);
                    continue;
                case TwainMessage.Done:
                    sawDone = true;
                    continue;
                default:
                    yield return message;
                    break;
            }
        }

        await WaitForExitAsync(process).ConfigureAwait(false);

        if (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new ScannerException("The scanner did not answer in time. Check it is switched on and not busy, then press Refresh.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (!sawDone)
        {
            logger.LogWarning("TWAIN helper {Exe} ended without finishing (exit code {Code})", Path.GetFileName(ExePath), SafeExitCode(process));
            throw new ScannerException("The scanner's TWAIN driver stopped unexpectedly. Restart the scanner and try again; if it keeps happening, reinstall the driver from the maker's website.");
        }
    }

    private TwainMessage? Parse(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<TwainMessage>(line, Json);
        }
        catch (JsonException)
        {
            logger.LogDebug("TWAIN helper wrote a non-protocol line: {Line}", line);
            return null;
        }
    }

    private void RequestCancel(Process process)
    {
        try
        {
            process.StandardInput.WriteLine(TwainRequest.CancelLine);
            process.StandardInput.Flush();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
        }

        // If the driver does not stop by itself, end the helper.
        _ = Task.Delay(CancelGrace).ContinueWith(_ => Kill(process), TaskScheduler.Default);
    }

    private static async Task WaitForExitAsync(Process process)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static int? SafeExitCode(Process process)
    {
        try
        {
            return process.HasExited ? process.ExitCode : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private async Task PumpStandardErrorAsync(Process process)
    {
        try
        {
            string? line;
            while ((line = await process.StandardError.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                logger.LogDebug("TWAIN helper stderr: {Line}", line);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}
