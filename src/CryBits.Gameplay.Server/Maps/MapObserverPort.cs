using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>One observer of a zone as map views see it.</summary>
/// <param name="Session">The observer's session identity value.</param>
/// <param name="Zone">The zone the observer follows.</param>
/// <param name="Character">The durable character identity.</param>
/// <param name="LocalPlayer">The zone-local entity handle of the character.</param>
public readonly record struct MapObserver(Guid Session, ZoneId Zone, EntityKey Character, EntityHandle LocalPlayer);

/// <summary>What the map feature asks of the server that owns the observers.</summary>
public interface IMapObservers
{
    /// <summary>The live content snapshot, or <see langword="null"/> before content loads.</summary>
    ContentSnapshot? Content { get; }

    /// <summary>Copies the live observers into <paramref name="observers"/>.</summary>
    /// <param name="observers">The caller's scratch list.</param>
    void Collect(ICollection<MapObserver> observers);

    /// <summary>Finds a live observer by its character identity.</summary>
    /// <param name="character">The durable identity.</param>
    /// <param name="observer">The observer when it is live and replicated.</param>
    /// <returns><see langword="true"/> when the character is observed.</returns>
    bool TryFind(EntityKey character, out MapObserver observer);

    /// <summary>Finds the world of a simulated zone.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="world">The world when the zone is simulated.</param>
    /// <returns><see langword="true"/> when the zone is simulated.</returns>
    bool TryFindZone(ZoneId zone, [NotNullWhen(true)] out World? world);

    /// <summary>Offers one fact to one session through the game's event route.</summary>
    /// <typeparam name="TFact">The registered event type.</typeparam>
    /// <param name="session">The observer's session identity value.</param>
    /// <param name="fact">The fact.</param>
    /// <param name="tick">The authoritative tick.</param>
    void Send<TFact>(Guid session, in TFact fact, Tick tick)
        where TFact : struct;
}
