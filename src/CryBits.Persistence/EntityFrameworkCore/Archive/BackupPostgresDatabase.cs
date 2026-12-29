using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using CryBits.Core.Results;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CryBits.Persistence.EntityFrameworkCore.Archive;

/// <summary>
/// Dumps, restores and reads schema details of PostgreSQL databases for backups.
/// </summary>
internal static class BackupPostgresDatabase
{
    public static async Task<Result<(string FilePath, string Schema)>> DumpAsync(
        string connectionString,
        string folder,
        CancellationToken cancellationToken
    )
    {
        var schema = await ReadSchemaAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var destination = Path.Combine(folder, "crybits.sql");
        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = [with(connectionString)];
        }
        catch (ArgumentException exception)
        {
            return Result<(string, string)>.Fail(
                BackupErrors.InvalidRequestError("The PostgreSQL connection string is invalid: " + exception.Message)
            );
        }

        var start = new ProcessStartInfo("pg_dump")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (
            var argument in new[]
            {
                "--format=plain",
                "--clean",
                "--if-exists",
                "--no-owner",
                "--no-privileges",
                "--file",
                destination,
            }
        )
        {
            start.ArgumentList.Add(argument);
        }

        AddConnectionArguments(start, builder);

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return Result<(string, string)>.Fail(BackupErrors.DatabaseFailedError("pg_dump could not be started."));
            }

            var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                return Result<(string, string)>.Fail(
                    BackupErrors.DatabaseFailedError("pg_dump failed: " + error.Trim())
                );
            }

            return Result<(string, string)>.Ok((destination, schema));
        }
        catch (Exception exception)
            when (exception is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return Result<(string, string)>.Fail(
                BackupErrors.DatabaseFailedError(
                    "pg_dump is not available or could not run; install the PostgreSQL client tools or use the database's own tools: "
                        + exception.Message
                )
            );
        }
    }

    public static async Task<Result> RestoreDumpAsync(
        string connectionString,
        string dumpPath,
        CancellationToken cancellationToken
    )
    {
        if (!File.Exists(dumpPath))
        {
            return Result.Fail(BackupErrors.CorruptError("The backup database dump is missing."));
        }

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = [with(connectionString)];
        }
        catch (ArgumentException exception)
        {
            return Result.Fail(
                BackupErrors.InvalidRequestError("The PostgreSQL connection string is invalid: " + exception.Message)
            );
        }

        var start = new ProcessStartInfo("psql")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "--set", "ON_ERROR_STOP=1", "--single-transaction", "--file", dumpPath })
        {
            start.ArgumentList.Add(argument);
        }

        AddConnectionArguments(start, builder);

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return Result.Fail(BackupErrors.RestoreFailedError("psql could not be started."));
            }

            var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0
                ? Result.Ok()
                : Result.Fail(BackupErrors.RestoreFailedError("psql failed: " + error.Trim()));
        }
        catch (Exception exception)
            when (exception is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return Result.Fail(
                BackupErrors.RestoreFailedError(
                    "psql is not available or could not run; restore the dump with the PostgreSQL tools: "
                        + exception.Message
                )
            );
        }
    }

    private static void AddConnectionArguments(ProcessStartInfo start, NpgsqlConnectionStringBuilder builder)
    {
        if (!string.IsNullOrWhiteSpace(builder.Host))
        {
            start.ArgumentList.Add("--host");
            start.ArgumentList.Add(builder.Host);
        }

        if (builder.Port > 0)
        {
            start.ArgumentList.Add("--port");
            start.ArgumentList.Add(builder.Port.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(builder.Username))
        {
            start.ArgumentList.Add("--username");
            start.ArgumentList.Add(builder.Username);
        }

        if (!string.IsNullOrWhiteSpace(builder.Database))
        {
            start.ArgumentList.Add("--dbname");
            start.ArgumentList.Add(builder.Database);
        }

        if (!string.IsNullOrEmpty(builder.Password))
        {
            start.Environment["PGPASSWORD"] = builder.Password;
        }
    }

    private static async Task<string> ReadSchemaAsync(string connectionString, CancellationToken cancellationToken)
    {
        try
        {
            await using var context = new PostgresCryBitsDbContext(connectionString);
            var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
            return applied.LastOrDefault() ?? "none";
        }
        catch (Exception exception)
            when (exception is DbException or DbUpdateException or InvalidOperationException or ArgumentException)
        {
            return "unknown";
        }
    }
}
