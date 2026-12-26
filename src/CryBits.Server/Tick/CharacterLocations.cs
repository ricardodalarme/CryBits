using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;

namespace CryBits.Server.Ticking;

/// <summary>A character in a zone's world and where it is.</summary>
internal readonly record struct SpawnedCharacter(ZoneId Zone, EntityKey Key, EntityHandle Handle);

/// <summary>
/// Where every character in the world is: those a session plays, and those that stay without one.
/// </summary>
internal sealed class CharacterLocations
{
    public Dictionary<SessionId, SpawnedCharacter> Spawned { get; } = [];

    public Dictionary<EntityKey, SpawnedCharacter> Lingering { get; } = [];

    /// <summary>Entities already warned about a destination that is not ready.</summary>
    public HashSet<EntityKey> UnavailableTransferWarnings { get; } = [];
}
