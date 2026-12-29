using CryBits.Client.Events;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Party;

namespace CryBits.Client.Party;

/// <summary>A party membership changed.</summary>
public sealed record PartyRaised : ClientEvent
{
    /// <summary>Creates a party event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The entity whose party membership changed.</param>
    /// <param name="change">The kind of change.</param>
    /// <param name="leader">The leader's durable identity, or the inviter for an invitation.</param>
    /// <returns>The event.</returns>
    public static PartyRaised Create(
        ulong serverTick,
        EntityKey entity,
        PartyChangeKind change,
        EntityKey leader = default
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            Target = leader,
            Change = change,
        };

    /// <summary>The kind of change.</summary>
    public PartyChangeKind Change { get; init; }
}
