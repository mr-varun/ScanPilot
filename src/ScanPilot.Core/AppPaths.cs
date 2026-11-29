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

    public string LibraryDatabase => Path.Combine(RootFolder, "Library", "library.db");

    public string ThumbnailsFolder => Path.Combine(RootFolder, "Library", "Thumbnails");

    public string PhoneInboxFolder => Path.Combine(RootFolder, "PhoneInbox");

    public static string DefaultOutputFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ScanPilot");
}
