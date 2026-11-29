using ScanPilot.Cli;
using ScanPilot.Core;

return await CliApp.RunAsync(args, Console.Out, Console.Error, AppPaths.Default, includeTestScanner: false);
