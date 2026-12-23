using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;

namespace CryBits.Client.World;

/// <summary>
/// Reads the optional drop feedback of a content rarity for an item.
/// </summary>
public static class RarityFeedback
{
    /// <summary>Returns the sound played when an item of the item's rarity drops.</summary>
    /// <param name="definitions">The content definitions.</param>
    /// <param name="item">The dropped item.</param>
    /// <returns>The sound asset, or <see langword="null"/> when the rarity sets none.</returns>
    public static AssetId? DropSound(DefinitionSet definitions, ItemDefinition item)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(item);
        return item.Rarity is { } id
            && definitions.Rarities.TryGet(id, out var rarity)
            && rarity is not null
            ? rarity.DropSound
            : null;
    }

    /// <summary>Returns the radius in world units of the light an item of its rarity sheds on the ground.</summary>
    /// <param name="definitions">The content definitions.</param>
    /// <param name="item">The item on the ground.</param>
    /// <returns>The radius, or zero when the rarity sets no light.</returns>
    public static int GroundLightRadius(DefinitionSet definitions, ItemDefinition item)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(item);
        return item.Rarity is { } id
            && definitions.Rarities.TryGet(id, out var rarity)
            && rarity is not null
            ? Math.Max(0, rarity.GroundLight)
            : 0;
    }

    /// <summary>Returns the translucent light colour of an item's rarity.</summary>
    /// <param name="definitions">The content definitions.</param>
    /// <param name="item">The item on the ground.</param>
    /// <returns>The light colour, or <see langword="null"/> when the item has no rarity light.</returns>
    public static Rgba? GroundLightColor(DefinitionSet definitions, ItemDefinition item)
    {
        if (GroundLightRadius(definitions, item) <= 0
            || item.Rarity is not { } id
            || !definitions.Rarities.TryGet(id, out var rarity)
            || rarity is null)
        {
            return null;
        }

        return new Rgba(rarity.Color.R, rarity.Color.G, rarity.Color.B, 48);
    }
}
