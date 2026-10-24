using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Server.Ticking;
using SimulationWorld = CryBits.Simulation.Ecs.World;

namespace CryBits.Server.Ingress;

/// <summary>
/// Resolves a session's stable character key to the zone-local handle of its entity.
/// </summary>
/// <remarks>
/// <para>
/// The world keeps no key index by design, so ingress builds one per zone per tick by walking the zone's
/// live entities in ascending slot order. Duplicate keys cannot be authored by the simulation, but the
/// index keeps the first slot deterministically instead of depending on walk order if they ever appear.
/// </para>
/// <para>
/// A handle is authoritative only for the tick it was resolved in. The index is rebuilt when the tick
/// changes or when a different zone is asked for, so a stale handle from a previous tick can never be
/// handed to a typed command.
/// </para>
/// </remarks>
internal sealed class ZoneActorIndex
{
    private readonly Dictionary<EntityKey, EntityHandle> _handles = [];
    private SimulationWorld? _world;
    private Tick _tick;
    private bool _built;

    /// <summary>The number of entities indexed in the current snapshot.</summary>
    public int Count => _handles.Count;

    /// <summary>Resolves the handle of a key in the zone of the current tick.</summary>
    /// <param name="zone">The zone the acting entity lives in.</param>
    /// <param name="tick">The tick being processed.</param>
    /// <param name="key">The session's stable character key.</param>
    /// <param name="handle">The live handle when the key is present.</param>
    /// <returns><see langword="true"/> when the entity is alive in the zone.</returns>
    public bool TryResolve(
        Simulation.Zones.ZoneState zone,
        Tick tick,
        EntityKey key,
        out EntityHandle handle)
    {
        ArgumentNullException.ThrowIfNull(zone);

        if (!_built
            || !ReferenceEquals(_world, zone.World)
            || _tick != tick)
        {
            Rebuild(zone.World, tick);
        }

        return _handles.TryGetValue(key, out handle);
    }

    /// <summary>Rebuilds the index from the live entities of one world.</summary>
    private void Rebuild(SimulationWorld world, Tick tick)
    {
        _handles.Clear();
        _world = world;
        _tick = tick;
        _built = true;

        foreach (var handle in world.Entities.Alive())
        {
            _handles.TryAdd(world.Entities.Key(handle), handle);
        }
    }
}
