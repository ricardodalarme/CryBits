using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Party;

/// <summary>
/// A fact: the party membership of one player changed.
/// </summary>
/// <remarks>
/// Party membership is a world-scoped domain aggregate keyed by the durable <see cref="EntityKey"/>, not a
/// zone-local handle, so the fact names both the affected player and the party leader by durable identity.
/// The server delivers it only to the players entitled to see the transition; it never needs a zone
/// alias, so a member in another zone still learns about the change.
/// </remarks>
/// <param name="Entity">The durable identity of the affected player.</param>
/// <param name="Kind">The kind of membership change.</param>
/// <param name="Leader">The durable identity of the party leader, or the inviter for <see cref="PartyChangeKind.Invited"/>.</param>
/// <param name="Tick">The tick at which the party changed.</param>
[Event("rpg.party_changed")]
public readonly partial record struct PartyChangedEvent(
    EntityKey Entity,
    PartyChangeKind Kind,
    EntityKey Leader,
    Tick Tick
);
