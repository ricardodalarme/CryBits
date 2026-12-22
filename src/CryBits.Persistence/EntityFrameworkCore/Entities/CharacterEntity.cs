namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>
/// The stored shape of a <see cref="Models.CharacterRecord"/>.
/// </summary>
/// <remarks>
/// The state document is stored as an opaque JSON text; the provider project owns its serialization
/// and the rest of the engine never sees it.
/// </remarks>
public sealed class CharacterEntity
{
    /// <summary>The character identity.</summary>
    public Guid Id { get; set; }

    /// <summary>The owning account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The unique, normalized character name.</summary>
    public string NameNormalized { get; set; } = string.Empty;

    /// <summary>The character name spelling shown in game.</summary>
    public string NameDisplay { get; set; } = string.Empty;

    /// <summary>The character's class at the row level.</summary>
    public Guid ClassId { get; set; }

    /// <summary>The serialized durable character document.</summary>
    public string StateJson { get; set; } = string.Empty;

    /// <summary>The schema version of <see cref="StateJson"/>.</summary>
    public int StateSchemaVersion { get; set; }

    /// <summary>The content revision the state was written against.</summary>
    public Guid ContentRevision { get; set; }

    /// <summary>The optimistic concurrency token.</summary>
    public long Version { get; set; }

    /// <summary>When the character was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the character row was last written.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>When the character was last seen, or <see langword="null"/> when never.</summary>
    public DateTimeOffset? LastSeenAt { get; set; }
}
