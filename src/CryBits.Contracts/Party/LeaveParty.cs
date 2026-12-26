using CryBits.Contracts.Modules;

namespace CryBits.Contracts.Party;

/// <summary>Leave the party.</summary>
[Command("rpg.party_leave")]
public readonly partial record struct LeaveParty();
