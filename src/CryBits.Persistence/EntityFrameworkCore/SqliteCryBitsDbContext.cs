using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore;

/// <summary>
/// The SQLite context.
/// </summary>
/// <remarks>
/// UTC timestamps map to <c>TEXT</c> and state documents map to <c>TEXT</c>, both in the provider's
/// round-trippable textual form. Use this context through an <see cref="EfPersistenceStore"/>.
/// </remarks>
public sealed class SqliteCryBitsDbContext : CryBitsDbContext
{
    /// <summary>Creates the context over provider options.</summary>
    /// <param name="options">The SQLite provider options.</param>
    public SqliteCryBitsDbContext(DbContextOptions<SqliteCryBitsDbContext> options)
        : base(options)
    {
    }

    /// <summary>Creates the context over a connection string.</summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    public SqliteCryBitsDbContext(string connectionString)
        : base(BuildOptions(connectionString))
    {
    }

    /// <inheritdoc />
    public override PersistenceProvider Provider => PersistenceProvider.Sqlite;

    /// <summary>Builds SQLite options from a connection string.</summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <returns>The provider options.</returns>
    /// <exception cref="ArgumentException">The connection string is blank.</exception>
    public static DbContextOptions<SqliteCryBitsDbContext> BuildOptions(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<SqliteCryBitsDbContext>()
            .UseSqlite(connectionString)
            .Options;
    }
}
