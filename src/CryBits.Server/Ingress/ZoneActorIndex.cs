using CryBits.Core.Ids;
using CryBits.Core.Time;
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
/// The index is cached per zone for exactly one tick. Sessions are visited in session order, not zone
/// order, so a per-session rebuild would walk a zone once per session whenever two sessions alternate
/// zones; instead the first session of a zone in a tick builds its index and every later session of that
/// zone reuses it. <see cref="BeginTick"/> drops the previous tick's maps, so the cache can never serve a
/// stale handle or grow with the number of zones ever simulated.
/// </para>
/// <para>
/// A handle is authoritative only for the tick it was resolved in. A stale handle from a previous tick is
/// therefore never handed to a typed command.
/// </para>
/// </remarks>
internal sealed class ZoneActorIndex
{
    private readonly Dictionary<ZoneId, ZoneHandles> _zones = [];

    /// <summary>The number of zone indexes built since the last <see cref="BeginTick"/>.</summary>
    public int BuildsThisTick { get; private set; }

    /// <summary>Starts the index cache of one tick and drops every map of the previous tick.</summary>
    /// <param name="tick">The tick the index will be built for.</param>
    public void BeginTick(Tick tick)
    {
        _zones.Clear();
        BuildsThisTick = 0;
    }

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

        if (!_zones.TryGetValue(zone.Id, out var cached) || cached.Tick != tick)
        {
            cached = new ZoneHandles(tick, Build(zone.World));
            _zones[zone.Id] = cached;
            BuildsThisTick++;
        }

        return cached.Handles.TryGetValue(key, out handle);
    }

    /// <summary>Builds the key-to-handle map of one world.</summary>
    private static Dictionary<EntityKey, EntityHandle> Build(SimulationWorld world)
    {
        var handles = new Dictionary<EntityKey, EntityHandle>(world.Entities.AliveCount);

        foreach (var handle in world.Entities.Alive())
        {
            handles.TryAdd(world.Entities.Key(handle), handle);
        }

        return handles;
    }

    /// <summary>One zone's map for one tick.</summary>
    /// <param name="Tick">The tick the map was built for.</param>
    /// <param name="Handles">The key-to-handle map.</param>
    private sealed record ZoneHandles(Tick Tick, Dictionary<EntityKey, EntityHandle> Handles);
}
