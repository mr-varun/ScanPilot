using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using ScanPilot.App.Services;
using ScanPilot.App.ViewModels;
using ScanPilot.Core;
using ScanPilot.Core.Presets;
using ScanPilot.Core.Scanning;
using ScanPilot.Core.Settings;
using ScanPilot.Drivers.Escl;
using ScanPilot.Drivers.Twain;
using ScanPilot.Drivers.Virtual;
using ScanPilot.Drivers.Wia;
using ScanPilot.Export;
using Serilog;

namespace ScanPilot.App;

public partial class App : Application
{
    private readonly IHost _host;
    private readonly ILogger<App> _logger;

    public App()
    {
        InitializeComponent();
        _host = BuildHost();
        _logger = GetService<ILogger<App>>();

        UnhandledException += (_, e) =>
        {
            _logger.LogCritical(e.Exception, "Unhandled UI exception");
            Log.CloseAndFlush();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            _logger.LogCritical(e.ExceptionObject as Exception, "Fatal unhandled exception");
            Log.CloseAndFlush();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _logger.LogError(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };
    }

    public static new App Current => (App)Application.Current;

    public MainWindow? MainWindow { get; private set; }

    public static T GetService<T>()
        where T : notnull => Current._host.Services.GetRequiredService<T>();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _logger.LogInformation("ScanPilot {Version} starting on {Os}", typeof(App).Assembly.GetName().Version, Environment.OSVersion);

        // Remove working folders left behind by crashes or old runs.
        _ = Task.Run(() =>
        {
            var removed = GetService<IScanSessionStore>().CleanupOldSessions(TimeSpan.FromDays(2));
            if (removed > 0)
            {
                _logger.LogInformation("Removed {Count} old session folder(s)", removed);
            }
        });

        MainWindow = new MainWindow();
        MainWindow.Closed += (_, _) => Log.CloseAndFlush();
        MainWindow.Activate();

        // Quietly fetch an update in the background; it is offered in Settings and applied on restart.
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(20));
            var updates = GetService<UpdateService>();
            if (updates.IsInstalled)
            {
                var result = await updates.CheckAndDownloadAsync();
                _logger.LogInformation("Background update check: {State}", result.State);
            }
        });
    }

    private static IHost BuildHost()
    {
        var paths = AppPaths.Default;
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());

        builder.Services.AddSerilog(config => config
            .MinimumLevel.Debug()
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(paths.LogsFolder, "scanpilot-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}"));

        // Core
        builder.Services.AddSingleton(paths);
        builder.Services.AddSingleton<ISettingsService, JsonSettingsService>();
        builder.Services.AddSingleton<IScanSessionStore, ScanSessionStore>();
        builder.Services.AddSingleton<IPresetService, PresetService>();
        builder.Services.AddSingleton<IScannerService, ScannerService>();

        // Scanner drivers (eSCL network scanning comes next)
        builder.Services.AddSingleton<IScannerDriver, WiaScannerDriver>();
        builder.Services.AddSingleton(new TwainDriverOptions());
        builder.Services.AddSingleton<IScannerDriver, TwainScannerDriver>();
        builder.Services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromMinutes(3) }); // big scans take a while
        builder.Services.AddSingleton<IEsclDiscovery, DnssdEsclDiscovery>();
        builder.Services.AddSingleton<IScannerDriver, EsclScannerDriver>();
        builder.Services.AddSingleton<IScannerDriver>(_ => new VirtualScannerDriver(VirtualScannerOptions.FromEnvironment()));

        // Export
        builder.Services.AddSingleton<IExportService, ExportService>();
        builder.Services.AddSingleton<UpdateService>();
        builder.Services.AddSingleton<ScanPilot.Core.Ocr.IOcrService, ScanPilot.Ocr.WindowsOcrService>();
        builder.Services.AddSingleton<ScanPilot.Import.FileImporter>();
        builder.Services.AddSingleton<ScanPilot.Library.ILibraryService>(sp =>
            new ScanPilot.Library.LibraryService(paths.LibraryDatabase, sp.GetRequiredService<ILogger<ScanPilot.Library.LibraryService>>()));
        builder.Services.AddSingleton<LibraryViewModel>();
        builder.Services.AddSingleton<SaveFlow>();

        // Shared pages + ViewModels (Scan and Editor keep their state while you switch pages)
        builder.Services.AddSingleton<DocumentWorkspace>();
        builder.Services.AddSingleton<ScanViewModel>();
        builder.Services.AddSingleton<EditorViewModel>();
        builder.Services.AddSingleton<PresetsViewModel>();
        builder.Services.AddTransient<SettingsViewModel>();

        return builder.Build();
    }
}
