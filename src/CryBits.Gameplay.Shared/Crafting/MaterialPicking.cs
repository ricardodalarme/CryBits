using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Shared.Crafting;

/// <summary>
/// Which items of a bag a recipe uses up. The server takes them and the player's window counts them with the same
/// rule.
/// </summary>
public static class MaterialPicking
{
    /// <summary>
    /// Takes the materials of a number of attempts out of the usable slots: named items first, then categories
    /// from the deepest to the widest.
    /// </summary>
    /// <param name="definitions">The items and their category tree.</param>
    /// <param name="recipe">The recipe. Its tools are left for last.</param>
    /// <param name="usable">
    /// The bag, with every slot that may not be used, such as one offered in a trade, already empty. What is taken
    /// is removed from it.
    /// </param>
    /// <param name="times">How many attempts to take materials for.</param>
    /// <param name="missing">Empty, or one entry per material, which receives how many of it were not found.</param>
    /// <returns>Whether every material was found.</returns>
    public static bool Take(
        DefinitionSet definitions,
        RecipeDefinition recipe,
        Span<ItemStack> usable,
        int times,
        Span<long> missing
    )
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(recipe);
        var materials = recipe.Ingredients;
        Span<int> ranks = stackalloc int[materials.Length];
        Span<int> order = stackalloc int[materials.Length];
        for (var index = 0; index < materials.Length; index++)
        {
            ranks[index] = Rank(definitions, materials[index]);
            var at = index;
            for (; at > 0 && ranks[order[at - 1]] < ranks[index]; at--)
            {
                order[at] = order[at - 1];
            }

            order[at] = index;
        }

        var all = true;
        foreach (var index in order)
        {
            var left = (long)materials[index].Amount * times;
            // What a more specific material or a tool also wants is only used when nothing else is left.
            for (var pass = 0; pass < 2 && left > 0; pass++)
            {
                for (var slot = 0; slot < usable.Length && left > 0; slot++)
                {
                    var stack = usable[slot];
                    if (
                        stack.IsEmpty
                        || !Matches(definitions, materials[index], stack.Item)
                        || (pass == 0 && Wanted(definitions, recipe, ranks, index, stack.Item))
                    )
                    {
                        continue;
                    }

                    var taken = (int)Math.Min(stack.Amount, left);
                    left -= taken;
                    usable[slot] =
                        taken == stack.Amount ? ItemStack.Empty : new ItemStack(stack.Item, stack.Amount - taken);
                }
            }

            all &= left <= 0;
            if (!missing.IsEmpty)
            {
                missing[index] = Math.Max(0, left);
            }
        }

        return all;
    }

    /// <summary>Whether an item counts as a material.</summary>
    public static bool Matches(DefinitionSet definitions, RecipeMaterial material, ContentId<ItemDefinition> item)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(material);
        return material.Item is { } named
            ? named == item
            : material.Category is { } wanted
                && definitions.Items.TryGet(item, out var definition)
                && definition.Category is { } category
                && ItemCategoryRules.IsSameOrDescendant(definitions, category, wanted);
    }

    // A named item is the most specific; a category is more specific the deeper it is in the tree.
    private static int Rank(DefinitionSet definitions, RecipeMaterial material)
    {
        if (material.Category is not { } category)
        {
            return int.MaxValue;
        }

        var depth = 0;
        while (
            depth <= ItemCategoryDefinition.MaxCount
            && definitions.ItemCategories.TryGet(category, out var definition)
            && definition.Parent is { } parent
        )
        {
            category = parent;
            depth++;
        }

        return depth;
    }

    private static bool Wanted(
        DefinitionSet definitions,
        RecipeDefinition recipe,
        ReadOnlySpan<int> ranks,
        int material,
        ContentId<ItemDefinition> item
    )
    {
        foreach (var tool in recipe.Tools)
        {
            if (tool.Item == item)
            {
                return true;
            }
        }

        for (var other = 0; other < ranks.Length; other++)
        {
            if (ranks[other] > ranks[material] && Matches(definitions, recipe.Ingredients[other], item))
            {
                return true;
            }
        }

        return false;
    }
}
