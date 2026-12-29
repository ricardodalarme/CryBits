using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Server.Events;

/// <summary>
/// What running events ask of other systems in one zone: who is being walked, and which shops were opened
/// without a keeper. None of it is saved; a running event asks again after a restart.
/// </summary>
public sealed class EventStage
{
    private readonly Dictionary<EntityHandle, SceneWalk> _walks = [];

    // Where an NPC stood before each leg, so it can retrace them when the scene lets it go.
    private readonly Dictionary<EntityHandle, List<WorldPosition>> _trails = [];
    private readonly Dictionary<
        EntityHandle,
        (ContentId<ShopDefinition> Shop, MapId Map, WorldPosition At)
    > _counters = [];
    private readonly List<EntityHandle> _released = [];

    /// <summary>What events asked of the NPC spawner and it has not done yet, oldest first.</summary>
    internal List<NpcRequest> NpcRequests { get; } = [];

    /// <summary>Asks for NPCs next to an event, until the copy has that many of the kind.</summary>
    public void Spawn(Guid placement, ContentId<NpcDefinition> npc, int count, MapId map, TilePosition at) =>
        NpcRequests.Add(new NpcRequest(placement, npc, count, map, at));

    /// <summary>Asks to take away the NPCs of a kind that events brought to a map.</summary>
    public void Remove(MapId map, ContentId<NpcDefinition> npc) =>
        NpcRequests.Add(new NpcRequest(default, npc, 0, map, default));

    /// <summary>Whether another player's scene has this one, so it cannot be moved yet.</summary>
    /// <param name="entity">Who would be moved.</param>
    /// <param name="owner">The player who asks.</param>
    public bool IsTaken(EntityHandle entity, EntityKey owner) =>
        _walks.TryGetValue(entity, out var walk) && walk.Owner != EntityKey.Empty && walk.Owner != owner;

    /// <summary>Sends an entity to a point, instead of where its input or its own plans take it.</summary>
    /// <param name="entity">Who walks; it must not be taken by another player.</param>
    /// <param name="owner">The player whose event asks.</param>
    /// <param name="map">The map of both points.</param>
    /// <param name="from">Where it stands.</param>
    /// <param name="target">Where it goes.</param>
    /// <param name="goesBack">Whether it returns to where the scene found it once released.</param>
    public void Walk(
        EntityHandle entity,
        EntityKey owner,
        MapId map,
        WorldPosition from,
        WorldPosition target,
        bool goesBack
    )
    {
        _walks[entity] = new SceneWalk(owner, map, target, Arrived: false);
        if (!goesBack)
        {
            return;
        }

        if (!_trails.TryGetValue(entity, out var trail))
        {
            _trails[entity] = trail = [];
        }

        // Coming back to a point already passed forgets the loop, so a repeating scene stays small.
        var known = trail.IndexOf(from);
        if (known < 0)
        {
            trail.Add(from);
        }
        else
        {
            trail.RemoveRange(known + 1, trail.Count - known - 1);
        }
    }

    /// <summary>Finds the walk of an entity.</summary>
    public bool TryGetWalk(EntityHandle entity, out SceneWalk walk) => _walks.TryGetValue(entity, out walk);

    /// <summary>
    /// Records that a walk is over, arrived or blocked. An NPC of a scene is kept at its place until
    /// <see cref="Release"/>; one on its way back takes its next leg.
    /// </summary>
    public void Arrive(EntityHandle entity, bool keep, bool reached = false)
    {
        if (!_walks.TryGetValue(entity, out var walk))
        {
            return;
        }

        if (walk.Owner == EntityKey.Empty)
        {
            var trail = _trails[entity];
            trail.RemoveAt(trail.Count - 1);
            if (trail.Count == 0)
            {
                Stop(entity);
            }
            else
            {
                _walks[entity] = walk with { Target = trail[^1] };
            }
        }
        else if (keep)
        {
            // A scene that walked it back to a point it passed leaves nothing from there on to retrace.
            if (
                reached
                && _trails.TryGetValue(entity, out var passed)
                && passed.IndexOf(walk.Target) is var at and >= 0
            )
            {
                passed.RemoveRange(at, passed.Count - at);
                if (passed.Count == 0)
                {
                    _trails.Remove(entity);
                }
            }

            _walks[entity] = walk with { Arrived = true };
        }
        else
        {
            Stop(entity);
        }
    }

    /// <summary>Forgets a walk and the way back, as when a fight takes over.</summary>
    public void Stop(EntityHandle entity)
    {
        _walks.Remove(entity);
        _trails.Remove(entity);
    }

    /// <summary>Lets everyone a player's event moved walk back and go about their business.</summary>
    public void Release(EntityKey owner)
    {
        if (_walks.Count == 0)
        {
            return;
        }

        _released.Clear();
        foreach (var (entity, walk) in _walks)
        {
            if (walk.Owner == owner)
            {
                _released.Add(entity);
            }
        }

        foreach (var entity in _released)
        {
            if (_trails.TryGetValue(entity, out var trail))
            {
                _walks[entity] = _walks[entity] with { Owner = EntityKey.Empty, Target = trail[^1], Arrived = false };
            }
            else
            {
                _walks.Remove(entity);
            }
        }
    }

    /// <summary>Records that a player opened a shop where they stand, with no keeper.</summary>
    public void OpenCounter(EntityHandle player, ContentId<ShopDefinition> shop, MapId map, WorldPosition at) =>
        _counters[player] = (shop, map, at);

    /// <summary>Whether the player is still close to where an event opened this shop.</summary>
    public bool AtCounter(
        EntityHandle player,
        ContentId<ShopDefinition> shop,
        MapId map,
        WorldPosition from,
        long range
    ) =>
        _counters.TryGetValue(player, out var counter)
        && counter.Shop == shop
        && counter.Map == map
        && counter.At.DistanceSquared(from) <= range * range;
}

/// <summary>One entity an event is walking.</summary>
/// <param name="Owner">The player whose event asks, or empty while it walks back after one.</param>
/// <param name="Map">The map of the target.</param>
/// <param name="Target">Where it goes.</param>
/// <param name="Arrived">Whether it is there, or was stopped, and only waits.</param>
public readonly record struct SceneWalk(EntityKey Owner, MapId Map, WorldPosition Target, bool Arrived);

// A count of zero removes.
internal readonly record struct NpcRequest(
    Guid Placement,
    ContentId<NpcDefinition> Npc,
    int Count,
    MapId Map,
    TilePosition At
);
