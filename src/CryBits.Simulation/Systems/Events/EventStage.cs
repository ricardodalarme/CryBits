using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Systems.Events;

/// <summary>
/// What running events ask of other systems in one zone: who is being walked, and which shops were opened
/// without a keeper. None of it is saved; a running event asks again after a restart.
/// </summary>
public sealed class EventStage
{
    private readonly Dictionary<EntityHandle, SceneWalk> _walks = [];
    private readonly Dictionary<EntityHandle, (ContentId<ShopDefinition> Shop, MapId Map, WorldPosition At)> _counters = [];
    private readonly List<EntityHandle> _released = [];

    /// <summary>Sends an entity to a point, instead of where its input or its own plans take it.</summary>
    /// <param name="entity">Who walks.</param>
    /// <param name="owner">The player whose event asks.</param>
    /// <param name="map">The map the point is on.</param>
    /// <param name="target">The point.</param>
    public void Walk(EntityHandle entity, EntityKey owner, MapId map, WorldPosition target) =>
        _walks[entity] = new SceneWalk(owner, map, target, Arrived: false);

    /// <summary>Finds the walk of an entity.</summary>
    public bool TryGetWalk(EntityHandle entity, out SceneWalk walk) => _walks.TryGetValue(entity, out walk);

    /// <summary>Records that a walk is over. An NPC is kept at its place until <see cref="Release"/>.</summary>
    public void Arrive(EntityHandle entity, bool keep)
    {
        if (!_walks.TryGetValue(entity, out var walk))
        {
            return;
        }

        if (keep)
        {
            _walks[entity] = walk with { Arrived = true };
        }
        else
        {
            _walks.Remove(entity);
        }
    }

    /// <summary>Ends one walk.</summary>
    public void Stop(EntityHandle entity) => _walks.Remove(entity);

    /// <summary>Lets everyone a player's event walked go about their business again.</summary>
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
            _walks.Remove(entity);
        }
    }

    /// <summary>Records that a player opened a shop where they stand, with no keeper.</summary>
    public void OpenCounter(EntityHandle player, ContentId<ShopDefinition> shop, MapId map, WorldPosition at) =>
        _counters[player] = (shop, map, at);

    /// <summary>Whether the player is still close to where an event opened this shop.</summary>
    public bool AtCounter(EntityHandle player, ContentId<ShopDefinition> shop, MapId map, WorldPosition from, long range) =>
        _counters.TryGetValue(player, out var counter)
        && counter.Shop == shop
        && counter.Map == map
        && counter.At.DistanceSquared(from) <= range * range;
}

/// <summary>One entity an event is walking.</summary>
/// <param name="Owner">The player whose event asks.</param>
/// <param name="Map">The map of the target.</param>
/// <param name="Target">Where it goes.</param>
/// <param name="Arrived">Whether it is there, or was stopped, and only waits.</param>
public readonly record struct SceneWalk(EntityKey Owner, MapId Map, WorldPosition Target, bool Arrived);
