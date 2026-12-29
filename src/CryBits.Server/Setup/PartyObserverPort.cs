using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Zones;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Setup;

/// <summary>Connects the party feature to the host's observers, zones and event route.</summary>
public sealed class PartyObserverPort : IPartyObservers
{
    private readonly ObserverDirectory _observers;
    private readonly EventRouter _router;
    private readonly IWorldRuntime _world;
    private readonly ILogger _logger;

    /// <summary>Creates the port over one tick host's observers and event route.</summary>
    /// <param name="observers">The per-observer replication state.</param>
    /// <param name="router">The game's event route.</param>
    /// <param name="world">The simulated zones.</param>
    /// <param name="logger">The server logger.</param>
    public PartyObserverPort(ObserverDirectory observers, EventRouter router, IWorldRuntime world, ILogger logger)
    {
        _observers = observers ?? throw new ArgumentNullException(nameof(observers));
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public void Collect(ICollection<PartyObserver> observers)
    {
        ArgumentNullException.ThrowIfNull(observers);
        foreach (var entry in _observers.Values)
        {
            if (entry.Observer is not null && !entry.CharacterKey.IsEmpty)
            {
                observers.Add(
                    new PartyObserver(entry.Session.Value, entry.Zone, entry.CharacterKey, entry.LocalPlayer)
                );
            }
        }
    }

    /// <inheritdoc />
    public bool TryReadMember(EntityKey member, out FixedString64 name, out int hp, out int maxHp)
    {
        name = default;
        hp = 0;
        maxHp = 0;
        if (
            !_observers.TryFind(member, out var entry)
            || _world.FindZone(entry.Zone) is not { } zone
            || !zone.World.Entities.IsAlive(entry.LocalPlayer)
            || !zone.World.Has<PlayerProfile>(entry.LocalPlayer)
            || !zone.World.Has<VitalPools>(entry.LocalPlayer)
        )
        {
            return false;
        }

        name = zone.World.Read<PlayerProfile>(entry.LocalPlayer).Name;
        var vitals = zone.World.Read<VitalPools>(entry.LocalPlayer);
        hp = vitals.Hp;
        maxHp = vitals.MaxHp;
        return true;
    }

    /// <inheritdoc />
    public void Send<TFact>(EntityKey character, in TFact fact, Tick tick)
        where TFact : struct
    {
        if (_observers.TryFind(character, out var entry))
        {
            _router.Offer(entry, in fact, tick);
        }
    }

    /// <inheritdoc />
    public void WarnDroppedChanges(int dropped, int total) =>
        _logger.LogWarning(
            "The party change ring dropped {DroppedCount} fact(s) before the drain ({TotalDroppedCount} total); some party transition notifications were lost.",
            dropped,
            total
        );
}
