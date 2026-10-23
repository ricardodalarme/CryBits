namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>
/// The stored shape of a <see cref="Models.PartyRecord"/> header.
/// </summary>
/// <remarks>
/// Membership lives in <see cref="PartyMemberEntity"/> so a character can be unique across all
/// parties with a single index.
/// </remarks>
public sealed class PartyEntity
{
    /// <summary>The party identity.</summary>
    public Guid Id { get; set; }

    /// <summary>The character that leads the party.</summary>
    public Guid LeaderCharacterId { get; set; }

    /// <summary>When the party was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The optimistic concurrency token.</summary>
    public long Version { get; set; }

    /// <summary>The membership rows of this party.</summary>
    public List<PartyMemberEntity> Members { get; } = [];

    /// <summary>The leader character row.</summary>
    public CharacterEntity? LeaderCharacter { get; set; }
}
