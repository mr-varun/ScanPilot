using Microsoft.Extensions.Logging;

namespace ScanPilot.App.Services;

/// <summary>
/// Async click handlers are "async void": an exception there crashes a WinUI app before
/// Application.UnhandledException can help. Every such handler goes through <see cref="RunAsync"/>.
/// </summary>
public static class SafeUi
{
    public static async Task RunAsync(Func<Task> action, Action<string> showError, string what)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            App.GetService<ILogger<App>>().LogError(ex, "UI action failed: {What}", what);
            showError($"Could not {what}. Details were written to the log file (Settings → Open logs).");
        }
    }
}
