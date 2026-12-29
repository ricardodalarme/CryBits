using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Maps;
using CryBits.Networking.Abstractions;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Zones;
using CryBits.Simulation.Ecs;

namespace CryBits.Server.Setup;

/// <summary>Connects the map view feature to the host's observers and event route.</summary>
public sealed class MapObserverPort : IMapObservers
{
    private readonly ObserverDirectory _observers;
    private readonly EventRouter _router;
    private readonly IWorldRuntime _world;
    private readonly IContentReadiness _content;

    /// <summary>Creates the port over one tick host's observers and event route.</summary>
    /// <param name="observers">The per-observer replication state.</param>
    /// <param name="router">The game's event route.</param>
    /// <param name="world">The simulated zones.</param>
    /// <param name="content">The live content.</param>
    public MapObserverPort(
        ObserverDirectory observers,
        EventRouter router,
        IWorldRuntime world,
        IContentReadiness content
    )
    {
        _observers = observers ?? throw new ArgumentNullException(nameof(observers));
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _content = content ?? throw new ArgumentNullException(nameof(content));
    }

    /// <inheritdoc />
    public ContentSnapshot? Content => _content.Snapshot;

    /// <inheritdoc />
    public void Collect(ICollection<MapObserver> observers)
    {
        ArgumentNullException.ThrowIfNull(observers);
        observers.Clear();
        foreach (var entry in _observers.Values)
        {
            if (entry.Observer is not null && !entry.CharacterKey.IsEmpty)
            {
                observers.Add(new MapObserver(entry.Session.Value, entry.Zone, entry.CharacterKey, entry.LocalPlayer));
            }
        }
    }

    /// <inheritdoc />
    public bool TryFind(EntityKey character, out MapObserver observer)
    {
        if (_observers.TryFind(character, out var entry))
        {
            observer = new MapObserver(entry.Session.Value, entry.Zone, entry.CharacterKey, entry.LocalPlayer);
            return true;
        }

        observer = default;
        return false;
    }

    /// <inheritdoc />
    public bool TryFindZone(ZoneId zone, out World world)
    {
        if (_world.FindZone(zone) is { } found)
        {
            world = found.World;
            return true;
        }

        world = null!;
        return false;
    }

    /// <inheritdoc />
    public void Send<TFact>(Guid session, in TFact fact, Tick tick)
        where TFact : struct
    {
        if (_observers.TryGetValue(new SessionId(session), out var entry))
        {
            _router.Offer(entry, in fact, tick);
        }
    }
}
