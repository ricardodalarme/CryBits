using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Party;
using CryBits.Simulation.Game;

namespace CryBits.Gameplay.Server.Party;

/// <summary>Parties share a copy of a party map.</summary>
/// <param name="parties">The parties of the world.</param>
public sealed class PartyMapCopyGroups(PartyRegistry parties) : IMapCopyGroups
{
    /// <inheritdoc />
    public ulong GroupOf(EntityKey character) => parties.TryGetPartyId(character, out var party) ? party.Value : 0;

    /// <inheritdoc />
    public bool Exists(ulong group) => parties.TryGetParty(new PartyId(group), out _);
}
