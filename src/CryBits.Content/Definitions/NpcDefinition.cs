using System.Collections.Immutable;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>
/// A non-player character archetype with combat stats, behavior, and drops.
/// </summary>
public sealed record NpcDefinition : Definition<NpcDefinition>
{
    private readonly ContentId<ShopDefinition>? _shop;

    /// <summary>The asset used to render the NPC.</summary>
    public required AssetId Sprite { get; init; }

    /// <summary>The decision policy the NPC follows.</summary>
    public required NpcBehavior Behavior { get; init; }

    /// <summary>The NPC attributes used by combat resolution.</summary>
    public required StatBlock Stats { get; init; }

    /// <summary>The NPC vital pool.</summary>
    public required Vitals Vitals { get; init; }

    /// <summary>The distance in tiles at which the NPC notices a character.</summary>
    public required int AggroRangeTiles { get; init; }

    /// <summary>The movement speed in world units per tick.</summary>
    public required int MovementSpeed { get; init; }

    /// <summary>The independently rolled loot table of the NPC.</summary>
    public ImmutableArray<LootEntry> Drops { get; init; } = [];

    /// <summary>
    /// The shop the NPC opens when talked to, or <see langword="null"/> when it has no shop.
    /// </summary>
    /// <exception cref="ArgumentException">The value is an empty <see cref="ContentId{T}"/>.</exception>
    public ContentId<ShopDefinition>? Shop
    {
        get => _shop;
        init
        {
            if (value is { IsEmpty: true })
            {
                throw new ArgumentException(
                    "An optional shop reference must be null or a non-empty content identity.",
                    nameof(Shop));
            }

            _shop = value;
        }
    }

    /// <summary>The delay in seconds before a defeated NPC respawns.</summary>
    public required int RespawnSeconds { get; init; }
}
