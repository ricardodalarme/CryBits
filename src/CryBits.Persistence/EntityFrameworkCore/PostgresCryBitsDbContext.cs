using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore;

/// <summary>
/// The PostgreSQL context.
/// </summary>
/// <remarks>
/// UTC timestamps map to <c>timestamptz</c> and state documents map to <c>jsonb</c>. Use this context
/// through an <see cref="EfPersistenceStore"/>; do not hand it to server code.
/// </remarks>
public sealed class PostgresCryBitsDbContext : CryBitsDbContext
{
    /// <summary>Creates the context over provider options.</summary>
    /// <param name="options">The PostgreSQL provider options.</param>
    public PostgresCryBitsDbContext(DbContextOptions<PostgresCryBitsDbContext> options)
        : base(options)
    {
    }

    /// <summary>Creates the context over a connection string.</summary>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    public PostgresCryBitsDbContext(string connectionString)
        : base(BuildOptions(connectionString))
    {
    }

    /// <inheritdoc />
    public override PersistenceProvider Provider => PersistenceProvider.Postgres;

    /// <summary>Builds PostgreSQL options from a connection string.</summary>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <returns>The provider options.</returns>
    /// <exception cref="ArgumentException">The connection string is blank.</exception>
    public static DbContextOptions<PostgresCryBitsDbContext> BuildOptions(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<PostgresCryBitsDbContext>()
            .UseNpgsql(connectionString)
            .Options;
    }
}
