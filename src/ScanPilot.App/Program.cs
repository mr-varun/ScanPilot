using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;

namespace ScanPilot.App;

/// <summary>
/// Entry point. Velopack must run first: during install, update and uninstall it is started with special
/// arguments, does its work (shortcuts, cleanup) and exits before any window opens.
/// The rest mirrors the Main that WinUI would generate.
/// </summary>
public static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        VelopackApp.Build().Run();

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
    }
}
