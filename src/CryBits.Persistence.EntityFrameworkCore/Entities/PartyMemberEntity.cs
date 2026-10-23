namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>
/// One durable party membership.
/// </summary>
/// <remarks>
/// <see cref="CharacterId"/> is unique across the table, which is the storage-level guarantee that a
/// character belongs to at most one party.
/// </remarks>
public sealed class PartyMemberEntity
{
    /// <summary>The party identity.</summary>
    public Guid PartyId { get; set; }

    /// <summary>The member character identity.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>The party header.</summary>
    public PartyEntity? Party { get; set; }

    /// <summary>The member character row.</summary>
    public CharacterEntity? Character { get; set; }
}
