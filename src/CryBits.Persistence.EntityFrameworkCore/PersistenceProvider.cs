namespace CryBits.Persistence.EntityFrameworkCore;

/// <summary>
/// The relational providers this project maps the durable model onto.
/// </summary>
/// <remarks>
/// The provider is a storage detail. Server code depends on the W6-A contracts and only a composition
/// root picks a provider.
/// </remarks>
public enum PersistenceProvider
{
    /// <summary>PostgreSQL through Npgsql.</summary>
    Postgres = 0,

    /// <summary>SQLite through Microsoft.Data.Sqlite.</summary>
    Sqlite = 1,
}
