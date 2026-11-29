namespace ScanPilot.Core;

/// <summary>All on-disk locations used by ScanPilot. Root is injectable for tests.</summary>
public sealed class AppPaths(string rootFolder)
{
    public static AppPaths Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScanPilot"));

    public string RootFolder { get; } = rootFolder;

    public string SessionsFolder => Path.Combine(RootFolder, "Sessions");

    public string LogsFolder => Path.Combine(RootFolder, "Logs");

    public string SettingsFile => Path.Combine(RootFolder, "settings.json");

    public static string DefaultOutputFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ScanPilot");
}
