using Microsoft.Extensions.Logging;

namespace ScanPilot.Core.Scanning;

/// <summary>A working folder that holds the pages of one scan/edit session.</summary>
public sealed class ScanSession
{
    private int _pageCounter;

    internal ScanSession(string id, string folder)
    {
        Id = id;
        Folder = folder;
    }

    public string Id { get; }

    public string Folder { get; }

    /// <summary>Returns a unique, not-yet-existing file path for a new page.</summary>
    public string NewPagePath(string extension = ".png")
    {
        var n = Interlocked.Increment(ref _pageCounter);
        return Path.Combine(Folder, $"page_{n:D4}{extension}");
    }
}

public interface IScanSessionStore
{
    ScanSession CreateSession();

    /// <summary>Best-effort delete of a session folder (files may still be locked by thumbnails).</summary>
    void DeleteSession(ScanSession session);

    /// <summary>Deletes session folders older than <paramref name="maxAge"/> (leftovers from crashes).</summary>
    int CleanupOldSessions(TimeSpan maxAge);
}

public sealed class ScanSessionStore(AppPaths paths, ILogger<ScanSessionStore> logger) : IScanSessionStore
{
    public ScanSession CreateSession()
    {
        var id = $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}"[..24];
        var folder = Path.Combine(paths.SessionsFolder, id);
        Directory.CreateDirectory(folder);
        return new ScanSession(id, folder);
    }

    public void DeleteSession(ScanSession session)
    {
        try
        {
            if (Directory.Exists(session.Folder))
            {
                Directory.Delete(session.Folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // CleanupOldSessions will catch it on a later start.
            logger.LogDebug(ex, "Could not delete session {Folder} now", session.Folder);
        }
    }

    public int CleanupOldSessions(TimeSpan maxAge)
    {
        if (!Directory.Exists(paths.SessionsFolder))
        {
            return 0;
        }

        var removed = 0;
        var cutoff = DateTime.UtcNow - maxAge;
        foreach (var dir in new DirectoryInfo(paths.SessionsFolder).EnumerateDirectories())
        {
            if (dir.LastWriteTimeUtc >= cutoff)
            {
                continue;
            }

            try
            {
                dir.Delete(recursive: true);
                removed++;
            }
            catch (IOException ex)
            {
                logger.LogDebug(ex, "Could not delete old session {Folder}", dir.FullName);
            }
            catch (UnauthorizedAccessException ex)
            {
                logger.LogDebug(ex, "Could not delete old session {Folder}", dir.FullName);
            }
        }

        return removed;
    }
}
