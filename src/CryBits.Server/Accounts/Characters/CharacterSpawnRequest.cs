using CryBits.Core.Ids;
using CryBits.Persistence.Models;

namespace CryBits.Server.Accounts.Characters;

/// <summary>
/// The request to spawn one authenticated character.
/// </summary>
/// <param name="Record">The durable record loaded for the session.</param>
/// <param name="Key">The stable entity key assigned to the spawned entity.</param>
/// <param name="AccessLevel">The account access level copied into the player profile.</param>
/// <param name="StaffRoleId">The content identity of the account's assigned staff role, or empty for none.</param>
public sealed record CharacterSpawnRequest(
    CharacterRecord Record,
    EntityKey Key,
    byte AccessLevel,
    Guid StaffRoleId = default
)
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
