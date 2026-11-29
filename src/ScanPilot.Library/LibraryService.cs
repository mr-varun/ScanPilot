using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace ScanPilot.Library;

/// <summary>A saved document remembered by the library.</summary>
public sealed record LibraryEntry(
    long Id,
    string Path,
    string Title,
    DateTime Created,
    long Bytes,
    int Pages,
    string Format,
    string? ThumbnailPath)
{
    public bool Exists => File.Exists(Path);
}

public interface ILibraryService
{
    Task<long> AddAsync(string path, int pages, string? thumbnailPath, string? text, CancellationToken ct = default);

    /// <summary>Stores recognized text later (OCR runs in the background after saving).</summary>
    Task SetTextAsync(long id, string text, CancellationToken ct = default);

    /// <summary>Newest first. With a query: matches in the file name or in the text inside the scans.</summary>
    Task<IReadOnlyList<LibraryEntry>> SearchAsync(string? query, int limit = 300, CancellationToken ct = default);

    Task RemoveAsync(long id, CancellationToken ct = default);
}

/// <summary>SQLite database with an FTS5 full-text index over titles and OCR text.</summary>
public sealed class LibraryService : ILibraryService
{
    private readonly string _connectionString;
    private readonly ILogger<LibraryService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _ready;

    public LibraryService(string databasePath, ILogger<LibraryService> logger)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(databasePath)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        _logger = logger;
    }

    public async Task<long> AddAsync(string path, int pages, string? thumbnailPath, string? text, CancellationToken ct = default)
    {
        var info = new FileInfo(path);
        return await WithConnectionAsync(
            async db =>
            {
                await using var tx = await db.BeginTransactionAsync(ct).ConfigureAwait(false);

                // Saving over the same file replaces its entry.
                await using (var delete = Command(db, "DELETE FROM documents_fts WHERE rowid IN (SELECT id FROM documents WHERE path = $p); DELETE FROM documents WHERE path = $p;", ("$p", info.FullName)))
                {
                    await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                long id;
                await using (var insert = Command(
                    db,
                    "INSERT INTO documents(path, title, created, bytes, pages, format, thumbnail) VALUES($p, $t, $c, $b, $n, $f, $th); SELECT last_insert_rowid();",
                    ("$p", info.FullName),
                    ("$t", System.IO.Path.GetFileNameWithoutExtension(info.Name)),
                    ("$c", DateTime.UtcNow.ToString("O")),
                    ("$b", info.Exists ? info.Length : 0),
                    ("$n", pages),
                    ("$f", info.Extension.TrimStart('.').ToUpperInvariant()),
                    ("$th", (object?)thumbnailPath ?? DBNull.Value)))
                {
                    id = (long)(await insert.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
                }

                await using (var fts = Command(db, "INSERT INTO documents_fts(rowid, title, body) VALUES($id, $t, $body);", ("$id", id), ("$t", TitleWords(info.Name)), ("$body", text ?? "")))
                {
                    await fts.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await tx.CommitAsync(ct).ConfigureAwait(false);
                return id;
            },
            ct).ConfigureAwait(false);
    }

    public Task SetTextAsync(long id, string text, CancellationToken ct = default) =>
        WithConnectionAsync(
            async db =>
            {
                await using var update = Command(db, "UPDATE documents_fts SET body = $body WHERE rowid = $id;", ("$id", id), ("$body", text));
                await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                return 0;
            },
            ct);

    public Task<IReadOnlyList<LibraryEntry>> SearchAsync(string? query, int limit = 300, CancellationToken ct = default) =>
        WithConnectionAsync<IReadOnlyList<LibraryEntry>>(
            async db =>
            {
                var match = ToFtsQuery(query);
                var sql = match is null
                    ? "SELECT id, path, title, created, bytes, pages, format, thumbnail FROM documents ORDER BY created DESC LIMIT $limit;"
                    : "SELECT d.id, d.path, d.title, d.created, d.bytes, d.pages, d.format, d.thumbnail FROM documents_fts f JOIN documents d ON d.id = f.rowid WHERE documents_fts MATCH $q ORDER BY rank, d.created DESC LIMIT $limit;";
                await using var command = Command(db, sql, ("$limit", limit), ("$q", (object?)match ?? DBNull.Value));
                await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                var results = new List<LibraryEntry>();
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    results.Add(new LibraryEntry(
                        reader.GetInt64(0),
                        reader.GetString(1),
                        reader.GetString(2),
                        DateTime.Parse(reader.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind).ToLocalTime(),
                        reader.GetInt64(4),
                        reader.GetInt32(5),
                        reader.GetString(6),
                        reader.IsDBNull(7) ? null : reader.GetString(7)));
                }

                return results;
            },
            ct);

    public Task RemoveAsync(long id, CancellationToken ct = default) =>
        WithConnectionAsync(
            async db =>
            {
                await using var delete = Command(db, "DELETE FROM documents_fts WHERE rowid = $id; DELETE FROM documents WHERE id = $id;", ("$id", id));
                await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                return 0;
            },
            ct);

    /// <summary>
    /// Turns what people type into a safe FTS5 query: every word must appear, as a prefix
    /// ("inv 48" finds "invoice 4821"). Quotes and operators are neutralised.
    /// </summary>
    internal static string? ToFtsQuery(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var terms = text
            .Split((char[])[' ', '\t', '\n', '\r', '"', '\'', '(', ')', '*', ':', '^', '-', '+', ',', '.', '/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => $"\"{t}\"*")
            .ToList();
        return terms.Count == 0 ? null : string.Join(' ', terms);
    }

    /// <summary>"Invoice_2026-11-29_001" → "Invoice 2026 11 29 001" so file names are searchable by parts.</summary>
    private static string TitleWords(string fileName)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(fileName);
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }

        return sb.ToString();
    }

    private async Task<T> WithConnectionAsync<T>(Func<SqliteConnection, Task<T>> work, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var db = new SqliteConnection(_connectionString);
            await db.OpenAsync(ct).ConfigureAwait(false);
            if (!_ready)
            {
                await EnsureSchemaAsync(db, ct).ConfigureAwait(false);
                _ready = true;
            }

            return await work(db).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            _logger.LogError(ex, "Library database error");
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task EnsureSchemaAsync(SqliteConnection db, CancellationToken ct)
    {
        const string schema = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS documents(
                id INTEGER PRIMARY KEY,
                path TEXT NOT NULL UNIQUE,
                title TEXT NOT NULL,
                created TEXT NOT NULL,
                bytes INTEGER NOT NULL,
                pages INTEGER NOT NULL,
                format TEXT NOT NULL,
                thumbnail TEXT);
            CREATE VIRTUAL TABLE IF NOT EXISTS documents_fts USING fts5(title, body, tokenize = 'unicode61 remove_diacritics 2');
            """;
        await using var command = Command(db, schema);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }
}
