using CryBits.Core.Ids;

namespace CryBits.Client.Party;

/// <summary>One party member as the party window renders it.</summary>
/// <param name="Key">The member's durable identity.</param>
/// <param name="Name">The member's display name, or empty when unknown.</param>
/// <param name="Hp">The member's current health.</param>
/// <param name="MaxHp">The member's maximum health.</param>
public readonly record struct ClientPartyMember(EntityKey Key, string Name, int Hp, int MaxHp);
