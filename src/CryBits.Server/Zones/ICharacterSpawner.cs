using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Core.Time;
using CryBits.Server.Saving;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Zones;

/// <summary>
/// Materializes one authenticated character into a zone world.
/// </summary>
/// <remarks>
/// The spawn producer is the one place that turns a validated <see cref="CharacterSpawnRequest"/> into a
/// simulated entity. It is called only by the authoritative tick, assigns every component the character
/// snapshot extraction and replication require, reconciles the zone spatial index, restores the durable
/// party membership, and returns the zone-local handle to the session actor.
/// </remarks>
public interface ICharacterSpawner
{
    /// <summary>Spawns one validated character in a zone.</summary>
    /// <param name="zone">The zone that owns the world.</param>
    /// <param name="content">The pinned content snapshot the zone is simulated against.</param>
    /// <param name="spawn">The validated spawn request.</param>
    /// <param name="tick">The authoritative tick the spawn happens on.</param>
    /// <returns>The zone-local handle, or a stable failure when the character cannot be materialized.</returns>
    Result<EntityHandle> Spawn(
        ZoneState zone,
        ContentSnapshot content,
        CharacterSpawnRequest spawn,
        Tick tick = default
    );

    /// <summary>A player is back to a character that stayed in the world, so nothing is spawned.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="spawn">The validated spawn request.</param>
    void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) { }
}
