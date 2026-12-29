using CryBits.Client.Events;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Social;

namespace CryBits.Client.Social;

/// <summary>What another player leaves open, after the local player looked.</summary>
public sealed record PlayerInspectedRaised : ClientEvent
{
    /// <summary>Creates an event for what another player leaves open.</summary>
    public static PlayerInspectedRaised Create(EntityKey viewer, InspectionNotice seen) =>
        new()
        {
            ServerTick = (ulong)seen.Tick.Value,
            Subject = viewer,
            Seen = seen,
        };

    /// <summary>What was seen.</summary>
    public InspectionNotice? Seen { get; init; }
}
