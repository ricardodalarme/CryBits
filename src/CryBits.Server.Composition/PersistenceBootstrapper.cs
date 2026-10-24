using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Schema;
using CryBits.Server.Options;
using CryBits.Core.Results;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Server.Composition;

/// <summary>
/// Applies and verifies the durable schema for the configured provider.
/// </summary>
/// <remarks>
/// The host calls <see cref="ApplyMigrationsAsync"/> only for an explicit <c>--migrate</c> command or an
/// opt-in <c>AutoMigrate</c>. Production startup calls <see cref="VerifyAsync"/>, so a stale database
/// fails fast instead of being silently mutated.
/// </remarks>
public static class PersistenceBootstrapper
{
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
