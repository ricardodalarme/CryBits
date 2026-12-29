using System.Collections.Immutable;
using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Party;

/// <summary>The party roster, with member names and vitals, was pushed.</summary>
public sealed record PartyRosterRaised : ClientEvent
{
    /// <summary>Creates a party-roster event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="leader">The leader's durable identity, or empty when the party dissolved.</param>
    /// <param name="members">The members in join order.</param>
    /// <returns>The event.</returns>
    public static PartyRosterRaised Create(
        ulong serverTick,
        EntityKey leader,
        ImmutableArray<ClientPartyMember> members
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = leader,
            PartyMembers = members,
        };

    /// <summary>The members in join order.</summary>
    public ImmutableArray<ClientPartyMember> PartyMembers { get; init; }
}
