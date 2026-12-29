using CryBits.Client.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Crafting;

/// <summary>The server closed the local player's crafting place.</summary>
public sealed record CraftingClosedRaised : ClientEvent
{
    /// <summary>Creates a crafting-closed event.</summary>
    public static CraftingClosedRaised Create(ulong serverTick, EntityKey entity) =>
        new() { ServerTick = serverTick, Subject = entity };
}
