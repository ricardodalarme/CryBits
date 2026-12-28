using Microsoft.Data.Sqlite;

namespace CryBits.Persistence.EntityFrameworkCore;

/// <summary>
/// Marks a SQLite database as in use, so a repair or restore never changes it under a running server.
/// </summary>
/// <remarks>
/// The holder keeps a file beside the database open without sharing; the operating system frees it when
/// the process ends, however it ends. PostgreSQL databases are not covered: the lock is then empty.
/// </remarks>
public sealed class ServerDatabaseLock : IDisposable
{
    /// <summary>The ending of the lock file's name, which tools that copy a folder skip.</summary>
    public const string FileSuffix = ".server-lock";

    private readonly FileStream? _file;

    private ServerDatabaseLock(FileStream? file)
    {
        _file = file;
    }

    /// <summary>Takes the database for this process until the lock is disposed.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="provider">The database provider.</param>
    /// <returns>The lock, or <see langword="null"/> when a server or another repair holds the database.</returns>
    public static ServerDatabaseLock? TryAcquire(string connectionString, PersistenceProvider provider)
    {
        if (provider != PersistenceProvider.Sqlite)
        {
            return new ServerDatabaseLock(null);
        }

        var database = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (string.IsNullOrWhiteSpace(database) || database == ":memory:")
        {
            return new ServerDatabaseLock(null);
        }

        var path = Path.GetFullPath(database) + FileSuffix;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            return new ServerDatabaseLock(
                new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
            );
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _file?.Dispose();
}
