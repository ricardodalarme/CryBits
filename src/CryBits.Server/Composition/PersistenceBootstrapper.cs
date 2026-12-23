using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Schema;
using CryBits.Server.Options;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Server.Composition;

/// <summary>
/// Applies and verifies the durable schema for the configured provider.
/// </summary>
/// <remarks>
/// The host calls <see cref="ApplyMigrationsAsync"/> only for an explicit <c>--migrate</c> command.
/// Production startup calls <see cref="VerifyAsync"/>, so a stale database fails fast instead of being
/// silently mutated.
/// </remarks>
public static class PersistenceBootstrapper
{
    /// <summary>Takes the database for a running server until the result is disposed.</summary>
    /// <param name="options">The server options that name the database.</param>
    /// <returns>The lock, or <see langword="null"/> when another server or a repair holds the database.</returns>
    public static IDisposable? TryLockDatabase(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return ServerDatabaseLock.TryAcquire(
            options.ResolveConnectionString(),
            options.Persistence.Provider == ServerPersistenceProvider.Sqlite
                ? PersistenceProvider.Sqlite
                : PersistenceProvider.Postgres);
    }

    /// <summary>Applies pending migrations.</summary>
    /// <param name="options">The server options.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    /// <returns>A task that completes when the schema is current.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static async Task ApplyMigrationsAsync(
        ServerOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        await using var context = CreateContext(options);
        await EfPersistenceSchema.ApplyMigrationsAsync(context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Creates a SQLite database that has no schema yet; any other database is left alone.</summary>
    /// <param name="options">The server options.</param>
    /// <param name="cancellationToken">Cancels the creation.</param>
    /// <returns>A task that completes when a new database is ready.</returns>
    public static async Task CreateIfMissingAsync(
        ServerOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Persistence.Provider != ServerPersistenceProvider.Sqlite)
        {
            return;
        }

        await using var context = CreateContext(options);
        var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
        if (!applied.Any())
        {
            await EfPersistenceSchema.ApplyMigrationsAsync(context, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Verifies that the schema matches this build.</summary>
    /// <param name="options">The server options.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Success, or a stable persistence failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static async Task<Result> VerifyAsync(
        ServerOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        await using var context = CreateContext(options);
        return await EfPersistenceSchema.VerifyAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private static CryBitsDbContext CreateContext(ServerOptions options) =>
        options.Persistence.Provider switch
        {
            ServerPersistenceProvider.Sqlite => new SqliteCryBitsDbContext(options.ResolveConnectionString()),
            _ => new PostgresCryBitsDbContext(options.ResolveConnectionString()),
        };
}
