using System.Text;

namespace ScanPilot.Core.Export;

/// <summary>
/// Turns a template such as <c>Scan_{date}_{counter}</c> into a file name that does not exist yet.
/// Tokens: {date} (2026-11-29), {time} (143005), {counter} (001, the first free number).
/// </summary>
public static class FileNamer
{
    public static string Expand(string template, DateTime now, int counter)
    {
        var name = template
            .Replace("{date}", now.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", now.ToString("HHmmss"), StringComparison.OrdinalIgnoreCase)
            .Replace("{counter}", counter.ToString("D3"), StringComparison.OrdinalIgnoreCase);
        return Sanitize(name);
    }

    /// <summary>
    /// Returns a base name (no extension) for which none of <paramref name="extensions"/> + <paramref name="suffixes"/>
    /// exists in <paramref name="folder"/>.
    /// </summary>
    public static string NextAvailable(string folder, string template, DateTime now, IReadOnlyList<string> suffixes, string extension)
    {
        var usesCounter = template.Contains("{counter}", StringComparison.OrdinalIgnoreCase);
        for (var counter = 1; counter < 100_000; counter++)
        {
            var name = Expand(template, now, counter);
            if (!usesCounter && counter > 1)
            {
                name = $"{name} ({counter})";
            }

            if (suffixes.All(s => !File.Exists(Path.Combine(folder, name + s + extension))))
            {
                return name;
            }
        }

        return Expand(template, now, 0) + "_" + Guid.NewGuid().ToString("N")[..8];
    }

    public static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }

        var result = sb.ToString().Trim().TrimEnd('.');
        return result.Length == 0 ? "Scan" : result;
    }
}
