using CryBits.Core.Ids;
using CryBits.Persistence.Models;

namespace CryBits.Server.Characters;

/// <summary>
/// The request to spawn one authenticated character.
/// </summary>
/// <remarks>
/// The request keeps the durable record intact so the same value can be flushed back at the version the
/// server loaded. <see cref="Components"/> is derived exactly once by
/// <see cref="CharacterStateMapper"/>; no consumer re-maps individual fields.
/// </remarks>
/// <param name="Record">The durable record loaded for the session.</param>
/// <param name="Key">The stable entity key assigned to the spawned entity.</param>
/// <param name="AccessLevel">The account access level copied into the player profile.</param>
/// <param name="Components">The validated simulation components.</param>
/// <param name="Party">The authoritative durable party, or <see langword="null"/> when the character has none.</param>
public sealed record CharacterSpawnRequest(
    CharacterRecord Record,
    EntityKey Key,
    byte AccessLevel,
    PlayerSpawnComponents Components,
    PartyRecord? Party = null)
{
    /// <summary>The character identity.</summary>
    public Guid CharacterId => Record.Id;

    /// <summary>The owning account.</summary>
    public Guid AccountId => Record.AccountId;

    /// <summary>The durable state document.</summary>
    public CharacterState State => Record.State;

    /// <summary>The version the record was loaded at.</summary>
    public long Version => Record.Version;

}
