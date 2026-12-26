using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Modules;

/// <summary>The player an event could be sent to, as an audience rule sees them.</summary>
public interface IEventViewer
{
    /// <summary>The player's entity in this zone.</summary>
    EntityHandle Player { get; }

    /// <summary>Whether the player is this character. Never true for an empty key.</summary>
    bool Is(EntityKey character);

    /// <summary>Whether the player's client knows this entity. Never true for no entity.</summary>
    bool Sees(EntityHandle entity);

    /// <summary>Whether a place is in the player's view.</summary>
    bool SeesPlace(MapId map, WorldPosition at);
}

/// <summary>Decides whether one player is told of a fact, and what they receive.</summary>
/// <param name="fact">What happened.</param>
/// <param name="viewer">The player.</param>
/// <param name="sent">What the player receives. Every entity it names must be one they see, or none.</param>
/// <returns><see langword="false"/> to tell this player nothing.</returns>
public delegate bool EventDelivery<TFact, TSent>(in TFact fact, IEventViewer viewer, out TSent sent)
    where TFact : struct
    where TSent : struct;

/// <summary>Whether one player is told of a fact.</summary>
public delegate bool EventAudience<TFact>(in TFact fact, IEventViewer viewer)
    where TFact : struct;

/// <summary>Visits the events a game sends by its own audience rules.</summary>
public interface IEventDeliveryVisitor
{
    /// <summary>Called once per rule.</summary>
    /// <param name="delivery">The rule.</param>
    /// <param name="maxPerTick">The most one player is sent in a tick.</param>
    void Delivery<TFact, TSent>(EventDelivery<TFact, TSent> delivery, int maxPerTick)
        where TFact : struct
        where TSent : struct, IWireContract<TSent>;
}
