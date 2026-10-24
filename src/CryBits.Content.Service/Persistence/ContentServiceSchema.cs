using Microsoft.EntityFrameworkCore;

namespace CryBits.Content.Service.Persistence;

/// <summary>
/// Creates the content database schema on startup.
/// </summary>
/// <remarks>
/// <para>
/// Migration takes a PostgreSQL advisory lock so two replicas starting together cannot migrate
/// concurrently. Failure to reach the database is fatal for the host: a content service that cannot
/// persist a workspace or a promotion must not pretend to be available.
/// </para>
/// <para>
/// The lock key is constant for this service and independent of the game database lock.
/// </para>
/// </remarks>
public static class ContentServiceSchema
{
    /// <summary>The advisory lock key held while migrating the content database.</summary>
    public const long AdvisoryLockKey = 0x436F6E74656E74; // "Content"

    /// <summary>Applies pending migrations under an advisory lock.</summary>
    /// <param name="context">The content database context.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the schema is current.</returns>
    /// <exception cref="ContentDatabaseUnavailableException">The database cannot be reached or migrated.</exception>
    public static async Task EnsureAsync(ContentServiceDbContext context, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var locked = false;
        try
        {
            await context.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
            await context.Database.ExecuteSqlRawAsync(
                "SELECT pg_advisory_lock({0})",
                [AdvisoryLockKey],
                ct).ConfigureAwait(false);
            locked = true;

            await context.Database.MigrateAsync(ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new ContentDatabaseUnavailableException(
                "The content database is unavailable; the service cannot start.",
                exception);
        }
        finally
        {
            if (locked)
            {
                try
                {
                    await context.Database.ExecuteSqlRawAsync(
                        "SELECT pg_advisory_unlock({0})",
                        [AdvisoryLockKey],
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // Releasing the lock must never hide the migration failure that got us here.
                    _ = exception;
                }
            }

            await context.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>
/// The content database could not be reached or migrated.
/// </summary>
/// <remarks>
/// This is a startup failure, not a request failure: a content service without its database must not
/// serve traffic and silently lose workspaces.
/// </remarks>
public sealed class ContentDatabaseUnavailableException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The operator-facing message.</param>
    /// <param name="innerException">The provider failure.</param>
    public ContentDatabaseUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
