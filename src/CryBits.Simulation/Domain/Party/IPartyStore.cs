using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Domain.Party;

/// <summary>
/// One durable membership change the party registry asks the server to persist.
/// </summary>
/// <remarks>
/// A write is either the membership of one character or its removal. The leader is carried on every write
/// so a store can persist the roster without reading the registry, and the tick is the authoritative tick
/// the change was applied at.
/// </remarks>
/// <param name="Party">The party the write applies to.</param>
/// <param name="Leader">The leader of the party at the time of the write.</param>
/// <param name="Member">The character whose membership changed.</param>
/// <param name="IsMember"><see langword="true"/> for a join or a leader change, <see langword="false"/> for a removal.</param>
/// <param name="Tick">The tick at which the registry applied the change.</param>
public readonly record struct PartyMembershipWrite(
    PartyId Party,
    EntityKey Leader,
    EntityKey Member,
    bool IsMember,
    Tick Tick);

/// <summary>
/// The durability port of the party registry.
/// </summary>
/// <remarks>
/// <para>
/// The simulation owns this interface; the server implements it. <see cref="TryQueue"/> must enqueue the
/// write for the persistence worker and return: it is called on the authoritative tick thread, so it must
/// not open a database transaction, block, or mutate the world. It reports whether the bounded queue
/// accepted the write so the registry can count a rejection and the host can apply backpressure; the
/// registry keeps its authoritative state either way, and a later write or a periodic roster reconciliation
/// repairs the store.
/// </para>
/// <para>
/// Restoring a logged-in character into its party is a coordinator concern: the server loads the durable
/// roster and calls <see cref="PartyRegistry.Restore"/> with the party identity, leader, and members. The
/// durable model (W6-A/W7-H) identifies a party with a <see cref="Guid"/>; the mapping from that durable
/// identity to a <see cref="PartyId"/> is an explicit W7-H decision because this simulation type is a
/// <see langword="ulong"/>. Until then a host must derive the value from the durable identity
/// deterministically and must not invent a random value. This port carries only the write direction.
/// </para>
/// </remarks>
public interface IPartyStore
{
    /// <summary>Attempts to enqueue one durable membership change for the persistence worker.</summary>
    /// <param name="write">The change to persist. It is copied, never retained by reference.</param>
    /// <returns><see langword="true"/> when the bounded queue accepted the write.</returns>
    bool TryQueue(in PartyMembershipWrite write);
}
