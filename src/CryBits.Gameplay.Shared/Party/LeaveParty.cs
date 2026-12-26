using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Party;

/// <summary>Leave the party.</summary>
[Command("rpg.party_leave")]
public readonly partial record struct LeaveParty();
