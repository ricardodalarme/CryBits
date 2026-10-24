namespace CryBits.Server.Options;

/// <summary>
/// The database provider a dedicated or embedded server composes.
/// </summary>
/// <remarks>
/// This is the composition-facing spelling of the provider. The server layer never references the EF
/// Core project, so the provider is a plain enum until the composition root maps it.
/// </remarks>
public enum ServerPersistenceProvider
{
    /// <summary>PostgreSQL, used by a dedicated server.</summary>
    Postgres = 0,

    /// <summary>SQLite, used by tests and the offline host.</summary>
    Sqlite = 1,
}
