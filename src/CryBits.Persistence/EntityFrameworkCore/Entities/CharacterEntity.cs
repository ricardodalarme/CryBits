namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>
/// The stored shape of a <see cref="Records.CharacterRecord"/>.
/// </summary>
/// <remarks>
/// Goods and sections are stored as opaque JSON text; the provider project owns their serialization.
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

    /// <summary>The zone the character was last in.</summary>
    public Guid ZoneId { get; set; }

    /// <summary>The map the character was last on.</summary>
    public Guid MapId { get; set; }

    /// <summary>The world X position in sub-tile units.</summary>
    public int WorldX { get; set; }

    /// <summary>The world Y position in sub-tile units.</summary>
    public int WorldY { get; set; }

    /// <summary>The name of the facing direction.</summary>
    public string Facing { get; set; } = string.Empty;

    /// <summary>The floor the character stood on.</summary>
    public int Floor { get; set; }

    /// <summary>The level, for lists and search.</summary>
    public int Level { get; set; }

    /// <summary>The total played time in ticks.</summary>
    public long PlayedTicks { get; set; }

    /// <summary>The bag, equipment and owed items.</summary>
    public string GoodsJson { get; set; } = string.Empty;

    /// <summary>The named, versioned sections.</summary>
    public string SectionsJson { get; set; } = string.Empty;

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
