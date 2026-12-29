using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Server.Options;

namespace CryBits.Server.Setup;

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
        return ServerDatabaseLock.TryAcquire(options.ResolveConnectionString(), options.Persistence.Provider);
    }

    /// <summary>Applies pending migrations.</summary>
    /// <param name="options">The server options.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    /// <returns>A task that completes when the schema is current.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static Task ApplyMigrationsAsync(ServerOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return EfPersistenceSchema.ApplyMigrationsAsync(
            options.Persistence.Provider,
            options.ResolveConnectionString(),
            cancellationToken
        );
    }

    /// <summary>Creates a SQLite database that has no schema yet; any other database is left alone.</summary>
    /// <param name="options">The server options.</param>
    /// <param name="cancellationToken">Cancels the creation.</param>
    /// <returns>A task that completes when a new database is ready.</returns>
    public static Task CreateIfMissingAsync(ServerOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return EfPersistenceSchema.CreateIfMissingAsync(
            options.Persistence.Provider,
            options.ResolveConnectionString(),
            cancellationToken
        );
    }

    /// <summary>Verifies that the schema matches this build.</summary>
    /// <param name="options">The server options.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Success, or a stable persistence failure.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static Task<Result> VerifyAsync(ServerOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return EfPersistenceSchema.VerifyAsync(
            options.Persistence.Provider,
            options.ResolveConnectionString(),
            cancellationToken
        );
    }
}
