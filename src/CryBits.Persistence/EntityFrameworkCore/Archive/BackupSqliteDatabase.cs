using System.Collections.Immutable;
using System.Data.Common;
using CryBits.Core.Results;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Takes consistent snapshots and reads schema details of SQLite databases for backups.
/// </summary>
public static class BackupSqliteDatabase
{
    internal static async Task<Result<(string FilePath, string Schema)>> DumpAsync(
        string connectionString,
        string folder,
        CancellationToken cancellationToken
    )
    {
        var dataSource = DataSource(connectionString);
        if (dataSource.IsFailure)
        {
            return Result<(string, string)>.Fail(dataSource.Error);
        }

        if (!File.Exists(dataSource.Value))
        {
            return Result<(string, string)>.Fail(
                BackupErrors.DatabaseFailedError($"The SQLite database '{dataSource.Value}' does not exist.")
            );
        }

        var destination = Path.Combine(folder, "crybits.db");
        try
        {
            await using var context = new SqliteCryBitsDbContext(connectionString);
            var tables = await ReadTablesAsync(context, cancellationToken).ConfigureAwait(false);
            if (
                !tables.Contains("characters", StringComparer.Ordinal)
                || !tables.Contains("accounts", StringComparer.Ordinal)
            )
            {
                return Result<(string, string)>.Fail(
                    BackupErrors.DatabaseFailedError("The SQLite database has no CryBits schema to back up.")
                );
            }

            var schema = await ReadSchemaAsync(context, cancellationToken).ConfigureAwait(false);
            await VacuumIntoAsync(context, destination, cancellationToken).ConfigureAwait(false);
            return Result<(string, string)>.Ok((destination, schema));
        }
        catch (Exception exception)
            when (exception is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            return Result<(string, string)>.Fail(
                BackupErrors.DatabaseFailedError("The SQLite database could not be backed up: " + exception.Message)
            );
        }
    }

    /// <summary>Copies the database a restore is about to replace, including what only its log holds.</summary>
    internal static async Task CopyBeforeRestoreAsync(string database, string copy, CancellationToken cancellationToken)
    {
        try
        {
            var connection = new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString();
            await using var context = new SqliteCryBitsDbContext(connection);
            await VacuumIntoAsync(context, copy, cancellationToken).ConfigureAwait(false);
        }
        catch (DbException)
        {
            // A damaged database cannot be read through SQLite, and is a reason to restore. Keep its bytes.
            File.Copy(database, copy, overwrite: true);
            if (File.Exists(database + "-wal"))
            {
                File.Copy(database + "-wal", copy + "-wal", overwrite: true);
            }
        }
    }

    /// <summary>Reports whether a SQLite database at the given connection string has a CryBits schema.</summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Success when the database can be opened and holds the schema tables.</returns>
    public static async Task<Result> CheckSchemaAsync(
        string connectionString,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            await using var context = new SqliteCryBitsDbContext(connectionString);
            var tables = await ReadTablesAsync(context, cancellationToken).ConfigureAwait(false);
            return tables.Contains("characters", StringComparer.Ordinal)
                ? Result.Ok()
                : Result.Fail(BackupErrors.DatabaseFailedError("The database has no CryBits schema."));
        }
        catch (Exception exception) when (exception is DbException or DbUpdateException or InvalidOperationException)
        {
            return Result.Fail(
                BackupErrors.DatabaseFailedError("The database could not be read: " + exception.Message)
            );
        }
    }

    internal static async Task<ImmutableArray<string>> ReadTablesAsync(
        CryBitsDbContext context,
        CancellationToken cancellationToken
    )
    {
        var names = await context
            .Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type = 'table'")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. names];
    }

    /// <summary>Resolves the full file path of a SQLite connection string.</summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <returns>The full database path, or an invalid-request failure for missing or in-memory sources.</returns>
    public static Result<string> DataSource(string connectionString)
    {
        try
        {
            var builder = new SqliteConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(builder.DataSource) || builder.DataSource == ":memory:")
            {
                return Result<string>.Fail(
                    BackupErrors.InvalidRequestError("The SQLite connection string must name a database file.")
                );
            }

            return Result<string>.Ok(Path.GetFullPath(builder.DataSource));
        }
        catch (ArgumentException exception)
        {
            return Result<string>.Fail(
                BackupErrors.InvalidRequestError("The SQLite connection string is invalid: " + exception.Message)
            );
        }
    }

    private static Task<int> VacuumIntoAsync(DbContext context, string destination, CancellationToken cancellationToken)
    {
        // VACUUM INTO takes no parameter here; the path is quoted as a SQL literal.
        var statement = "VACUUM INTO '" + destination.Replace("'", "''", StringComparison.Ordinal) + "'";
        return context.Database.ExecuteSqlRawAsync(statement, cancellationToken);
    }

    private static async Task<string> ReadSchemaAsync(CryBitsDbContext context, CancellationToken cancellationToken)
    {
        try
        {
            var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
            return applied.LastOrDefault() ?? "none";
        }
        catch (Exception exception) when (exception is DbException or DbUpdateException or InvalidOperationException)
        {
            return "unknown";
        }
    }
}
