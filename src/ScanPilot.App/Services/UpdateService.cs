using Microsoft.Extensions.Logging;
using Velopack;
using Velopack.Sources;

namespace ScanPilot.App.Services;

public enum UpdateState
{
    NotInstalled,
    UpToDate,
    Ready,
    Failed,
}

public sealed record UpdateCheck(UpdateState State, string Message);

/// <summary>Updates from GitHub Releases (Velopack). Only works in the installed app, not in a dev build.</summary>
public sealed class UpdateService(ILogger<UpdateService> logger)
{
    public const string ReleasesUrl = "https://github.com/mr-varun/ScanPilot";

    private readonly UpdateManager _manager = new(new GithubSource(ReleasesUrl, accessToken: null, prerelease: false));
    private UpdateInfo? _pending;

    public string CurrentVersion => _manager.CurrentVersion?.ToString() ?? typeof(App).Assembly.GetName().Version?.ToString(3) ?? "dev";

    public bool IsInstalled => _manager.IsInstalled;

    /// <summary>Looks for a newer release and downloads it in the background.</summary>
    public async Task<UpdateCheck> CheckAndDownloadAsync()
    {
        if (!_manager.IsInstalled)
        {
            return new UpdateCheck(UpdateState.NotInstalled, "Updates work in the installed version of ScanPilot (this copy was started from the source code).");
        }

        try
        {
            _pending = await _manager.CheckForUpdatesAsync();
            if (_pending is null)
            {
                return new UpdateCheck(UpdateState.UpToDate, $"ScanPilot {CurrentVersion} is the newest version.");
            }

            await _manager.DownloadUpdatesAsync(_pending);
            return new UpdateCheck(UpdateState.Ready, $"Version {_pending.TargetFullRelease.Version} is ready. Restart ScanPilot to use it.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Update check failed");
            return new UpdateCheck(UpdateState.Failed, "Could not check for updates. Check the internet connection and try again later.");
        }
    }

    /// <summary>Installs the downloaded update and restarts the app.</summary>
    public void ApplyAndRestart()
    {
        if (_pending is not null)
        {
            _manager.ApplyUpdatesAndRestart(_pending);
        }
    }
}
