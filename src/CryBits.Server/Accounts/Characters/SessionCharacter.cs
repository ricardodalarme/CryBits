using CryBits.Core.Ids;
using CryBits.Persistence.Models;

namespace CryBits.Server.Accounts.Characters;

/// <summary>
/// The runtime snapshot of one character held by its session.
/// </summary>
/// <remarks>
/// The snapshot is the record plus the runtime identity and access level. It is the only value sent to
/// the persistence worker on drain, so a save cannot lose the entity key or the optimistic version.
/// </remarks>
/// <param name="Spawn">The spawn request the session loaded.</param>
public sealed record SessionCharacter(CharacterSpawnRequest Spawn)
{
    /// <summary>The durable record.</summary>
    public CharacterRecord Record => Spawn.Record;

    /// <summary>The character identity.</summary>
    public Guid CharacterId => Spawn.CharacterId;

    /// <summary>The owning account.</summary>
    public Guid AccountId => Spawn.AccountId;

    /// <summary>The stable entity key.</summary>
    public EntityKey Key => Spawn.Key;

    /// <summary>The version the record was loaded at.</summary>
    public long Version => Spawn.Version;

    /// <summary>The durable state document.</summary>
    public CharacterState State => Spawn.State;
}
