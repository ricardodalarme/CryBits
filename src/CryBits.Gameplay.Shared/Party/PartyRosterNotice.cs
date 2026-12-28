using System.Collections.Immutable;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Party;

/// <summary>One party member as the party window shows it.</summary>
/// <param name="Character">The durable identity.</param>
/// <param name="Name">The name.</param>
/// <param name="Hp">Current health.</param>
/// <param name="MaxHp">Most health.</param>
public readonly record struct PartyMemberLine(EntityKey Character, string Name, int Hp, int MaxHp);

/// <summary>A <see cref="PartyRosterEvent"/> as members receive it.</summary>
/// <param name="Party">The party.</param>
/// <param name="Leader">The leader, or empty when the party dissolved.</param>
/// <param name="Members">The members in join order.</param>
/// <param name="Tick">When.</param>
[Event("rpg.party_roster")]
public readonly partial record struct PartyRosterNotice(
    ulong Party,
    EntityKey Leader,
    ImmutableArray<PartyMemberLine> Members,
    Tick Tick
);
