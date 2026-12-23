using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// Answers the tree questions of item categories, such as whether a rule for <c>weapon</c> covers
/// <c>sword</c>.
/// </summary>
/// <remarks>
/// A category is covered by itself and by every ancestor through <see cref="ItemCategoryDefinition.Parent"/>.
/// The walks are bounded by <see cref="ItemCategoryDefinition.MaxCount"/> so a malformed cycle in a draft
/// cannot hang a system; content validation reports the cycle as an error.
/// </remarks>
public static class ItemCategoryRules
{
    /// <summary>Returns whether a category is the ancestor itself or descends from it.</summary>
    /// <param name="definitions">The definition set that owns the category tree.</param>
    /// <param name="category">The category of an item.</param>
    /// <param name="ancestor">The category a rule names.</param>
    /// <returns><see langword="true"/> when <paramref name="category"/> is or descends from <paramref name="ancestor"/>.</returns>
    public static bool IsSameOrDescendant(
        DefinitionSet definitions,
        ContentId<ItemCategoryDefinition> category,
        ContentId<ItemCategoryDefinition> ancestor)
    {
        if (category == ancestor)
        {
            return true;
        }

        var current = category;
        for (var depth = 0; depth <= ItemCategoryDefinition.MaxCount; depth++)
        {
            if (!definitions.ItemCategories.TryGet(current, out var definition)
                || definition?.Parent is not { } parent)
            {
                return false;
            }

            if (parent == ancestor)
            {
                return true;
            }

            current = parent;
        }

        return false;
    }

    /// <summary>Returns whether an item category fits a set of allowed categories.</summary>
    /// <param name="definitions">The definition set that owns the category tree.</param>
    /// <param name="allowed">The allowed categories; an empty set accepts any category.</param>
    /// <param name="itemCategory">The category of the item, or <see langword="null"/> when it has none.</param>
    /// <returns>
    /// <see langword="true"/> when the allowed set is empty, or when the item category is or descends from
    /// one allowed category.
    /// </returns>
    public static bool Fits(
        DefinitionSet definitions,
        ImmutableArray<ContentId<ItemCategoryDefinition>> allowed,
        ContentId<ItemCategoryDefinition>? itemCategory)
    {
        if (allowed.IsDefaultOrEmpty)
        {
            return true;
        }

        if (itemCategory is not { } category)
        {
            return false;
        }

        foreach (var candidate in allowed)
        {
            if (IsSameOrDescendant(definitions, category, candidate))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns whether the parent chain of a category loops back to itself.</summary>
    /// <param name="definitions">The definition set that owns the category tree.</param>
    /// <param name="category">The category to test.</param>
    /// <returns><see langword="true"/> when following parents returns to <paramref name="category"/>.</returns>
    public static bool HasCycle(
        DefinitionSet definitions,
        ContentId<ItemCategoryDefinition> category)
    {
        var current = category;
        for (var depth = 0; depth <= ItemCategoryDefinition.MaxCount; depth++)
        {
            if (!definitions.ItemCategories.TryGet(current, out var definition)
                || definition?.Parent is not { } parent)
            {
                return false;
            }

            if (parent == category)
            {
                return true;
            }

            current = parent;
        }

        return true;
    }
}
