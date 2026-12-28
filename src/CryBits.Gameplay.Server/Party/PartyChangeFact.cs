using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Party;

namespace CryBits.Gameplay.Server.Party;

/// <summary>
/// A fact: the party membership of one durable member changed.
/// </summary>
/// <remarks>
/// <para>
/// The party registry is cross-zone and keys every member by <see cref="EntityKey"/>, so it records a
/// membership change as a keyed fact rather than as a contract event. A keyed fact is the only shape that
/// survives a member being in another zone or offline, where no zone-local <see cref="EntityHandle"/> exists.
/// The world coordinator drains <see cref="PartyRegistry.PendingChanges"/> after the global phase, resolves
/// the member's live handle in the zone that hosts it, and emits a
/// <see cref="PartyChangedEvent"/> there. A member with no live handle needs no client push; its next login
/// reads the durable roster.
/// </para>
/// <para>
/// The facts are ordered by the mutation that produced them, so a coordinator that drains them in order
/// observes exactly the transitions the registry applied.
/// </para>
/// </remarks>
/// <param name="Member">The durable identity of the member the fact is about.</param>
/// <param name="Party">The party the change applied to; <see cref="PartyId.Empty"/> for an invite to a party that does not exist yet.</param>
/// <param name="Leader">The durable identity of the party leader, or the inviter for <see cref="PartyChangeKind.Invited"/>.</param>
/// <param name="Kind">The kind of membership change.</param>
/// <param name="Tick">The tick at which the change was applied.</param>
public readonly record struct PartyChangeFact(
    EntityKey Member,
    PartyId Party,
    EntityKey Leader,
    PartyChangeKind Kind,
    Tick Tick
);
