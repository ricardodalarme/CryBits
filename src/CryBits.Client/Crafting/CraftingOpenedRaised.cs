using CryBits.Client.Events;
using CryBits.Content.Definitions.Crafting;
using CryBits.Core.Ids;

namespace CryBits.Client.Crafting;

/// <summary>A crafting place opened for the local player.</summary>
public sealed record CraftingOpenedRaised : ClientEvent
{
    /// <summary>Creates a crafting-opened event.</summary>
    public static CraftingOpenedRaised Create(
        ulong serverTick,
        EntityKey entity,
        ContentId<CraftingStationDefinition> station
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            StationId = station,
        };

    /// <summary>The crafting place.</summary>
    public ContentId<CraftingStationDefinition> StationId { get; init; }
}
