using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Infrastructure;
using CryBits.Persistence.EntityFrameworkCore.Model;
using CryBits.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Schema;

/// <summary>
/// Applies and verifies the durable schema.
/// </summary>
/// <remarks>
/// <para>
/// Migrations are applied only when a host explicitly asks for it (development, a migration command, or
/// a test). Production hosts call <see cref="VerifyAsync"/> at startup so a stale or newer database
/// fails fast instead of surfacing as a runtime write failure.
/// </para>
/// <para>
/// PostgreSQL takes an advisory lock for the duration of the migration, so a rolling deploy cannot run
/// two migrators at once. SQLite is single-writer by construction.
/// </para>
/// </remarks>
public static class EfPersistenceSchema
{
    /// <summary>The PostgreSQL advisory lock key held while migrating.</summary>
    public const long MigrationAdvisoryLockKey = CryBitsModel.MigrationLockKey;

    /// <summary>Applies every pending migration.</summary>
    /// <param name="context">The context to migrate.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    /// <returns>A task that completes when the schema is current.</returns>
    /// <remarks>SQLite migrations run inside the provider's own transaction.</remarks>
    public static async Task ApplyMigrationsAsync(
        CryBitsDbContext context,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Provider != PersistenceProvider.Postgres)
        {
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await context
                .Database.ExecuteSqlRawAsync(
                    "SELECT pg_advisory_lock({0})",
                    new object[] { MigrationAdvisoryLockKey },
                    cancellationToken
                )
                .ConfigureAwait(false);
            try
            {
                await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    await context
                        .Database.ExecuteSqlRawAsync(
                            "SELECT pg_advisory_unlock({0})",
                            [MigrationAdvisoryLockKey],
                            CancellationToken.None
                        )
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
                {
                    // Releasing the advisory lock must not hide the migration failure that got us here;
                    // the connection is closed below, which releases the lock anyway.
                }
            }
        }
        finally
        {
            await context.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Checks that the database schema matches this build.</summary>
    /// <param name="context">The context to inspect.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>
    /// Success, or <c>persistence.invalid_state</c> naming the pending or unknown migrations, or
    /// <c>persistence.unavailable</c> when the history table or the database cannot be read.
    /// </returns>
    /// <remarks>
    /// A storage failure is a startup failure, not an exception: a missing history table (an unmigrated
    /// database) and an unreachable server both come back as a <see cref="Result"/>.
    /// </remarks>
    public static async Task<Result> VerifyAsync(
        CryBitsDbContext context,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        string[] expected;
        string[] applied;
        try
        {
            expected = [.. context.Database.GetMigrations()];
            applied = [.. await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)];
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(StorageErrors.Map(exception, "Verifying the database schema"));
        }

        var pending = expected.Except(applied, StringComparer.Ordinal).ToArray();
        if (pending.Length > 0)
        {
            return Result.Fail(
                PersistenceErrors.InvalidStateError(
                    $"The database schema is behind this build; pending migrations: {string.Join(", ", pending)}."
                )
            );
        }

        var unknown = applied.Except(expected, StringComparer.Ordinal).ToArray();
        return unknown.Length > 0
            ? Result.Fail(
                PersistenceErrors.InvalidStateError(
                    $"The database schema is newer than this build; unknown migrations: {string.Join(", ", unknown)}."
                )
            )
            : Result.Ok();
    }

    /// <summary>Checks that the expected content revision is the single live revision.</summary>
    /// <param name="context">The context to inspect.</param>
    /// <param name="expectedRevision">The revision this build was compiled against.</param>
    /// <param name="expectedSchemaHash">The content schema hash of the active catalog.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>
    /// Success, or <c>persistence.invalid_state</c> when no revision is live or the live revision does
    /// not match the build.
    /// </returns>
    public static async Task<Result> VerifyLiveRevisionAsync(
        CryBitsDbContext context,
        ContentRevision expectedRevision,
        ContentHash expectedSchemaHash,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        var live = await context
            .ContentRevisions.AsNoTracking()
            .Where(revision => revision.Status == ContentRevisionStatus.Live)
            .Select(revision => new { revision.Id, revision.SchemaHash })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (live is null)
        {
            return Result.Fail(
                PersistenceErrors.InvalidStateError(
                    "No content revision is live; activate one before starting the server."
                )
            );
        }

        if (live.Id != expectedRevision.Value)
        {
            return Result.Fail(
                PersistenceErrors.InvalidStateError(
                    $"The live content revision is {live.Id}, not the expected {expectedRevision.Value}."
                )
            );
        }

        return string.Equals(live.SchemaHash, expectedSchemaHash.ToHex(), StringComparison.Ordinal)
            ? Result.Ok()
            : Result.Fail(
                PersistenceErrors.InvalidStateError(
                    $"The live content revision {live.Id} was built from a different content schema."
                )
            );
    }

    /// <summary>Returns the provider name of the context's connection.</summary>
    /// <param name="context">The context to inspect.</param>
    /// <returns>The EF Core provider name (for example <c>Microsoft.EntityFrameworkCore.Sqlite</c>).</returns>
    /// <remarks>
    /// This is the provider this context was built with, not a value read from the migration history.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public static string? ActiveProvider(CryBitsDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Database.ProviderName;
    }
}
