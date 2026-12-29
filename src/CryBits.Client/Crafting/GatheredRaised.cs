using CryBits.Client.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Client.Crafting;

/// <summary>The local player gathered something.</summary>
public sealed record GatheredRaised : ClientEvent
{
    /// <summary>Creates a gathered event.</summary>
    public static GatheredRaised Create(
        ulong serverTick,
        EntityKey entity,
        ContentId<ItemDefinition> item,
        int amount
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            ItemId = item,
            Amount = amount,
        };

    /// <summary>The item received, or empty when nothing was found.</summary>
    public ContentId<ItemDefinition> ItemId { get; init; }

    /// <summary>How many items arrived.</summary>
    public int Amount { get; init; }
}
