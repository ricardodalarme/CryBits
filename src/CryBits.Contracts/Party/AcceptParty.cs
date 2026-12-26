using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Party;

/// <summary>Accept an invitation.</summary>
/// <param name="Leader">The leader.</param>
[Command("rpg.party_accept")]
public readonly partial record struct AcceptParty(EntityHandle Leader);
