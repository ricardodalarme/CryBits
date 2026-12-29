using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Game;

namespace CryBits.Gameplay.Server.Party;

/// <summary>Parties share a copy of a party map and widen each other's interest.</summary>
/// <param name="parties">The parties of the world.</param>
public sealed class PartyMapCopyGroups(PartyRegistry parties) : IGroupMembership
{
    /// <inheritdoc />
    public int Revision => parties.Revision;

    /// <inheritdoc />
    public int MaxMembers => PartyRegistry.MaxMembers;

    /// <inheritdoc />
    public ulong GroupOf(EntityKey character) => parties.TryGetPartyId(character, out var party) ? party.Value : 0;

    /// <inheritdoc />
    public bool Exists(ulong group) => parties.TryGetParty(new PartyId(group), out _);

    /// <inheritdoc />
    public int CopyMembers(EntityKey member, Span<EntityKey> members) => parties.CopyPartyMembers(member, members);

    /// <inheritdoc />
    public bool Remove(EntityKey member, Tick tick) => parties.TryLeave(tick, member, out _);
}
