using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// The catalogue of items offered by one merchant.
/// </summary>
public sealed record ShopDefinition : Definition<ShopDefinition>
{
    /// <summary>The items the shop offers. An empty array means the shop trades nothing.</summary>
    public ImmutableArray<ShopItem> Items { get; init; } = [];
}
