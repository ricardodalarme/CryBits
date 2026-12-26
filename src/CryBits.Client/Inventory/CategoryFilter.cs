using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Client.Inventory;

/// <summary>Which item category one grid shows.</summary>
public sealed class CategoryFilter(ScreenContext context)
{
    private ContentId<ItemCategoryDefinition>? _filter;

    /// <summary>The category shown, or "All".</summary>
    public string Text()
    {
        var filter = _filter;
        if (filter is not { } category)
        {
            return context.Texts.Local("ui.inventory.filter_all", "All");
        }

        return context.Content.Definitions.ItemCategories.TryGet(category, out var definition) && definition is not null
            ? context.Texts.Text(definition.Name)
            : context.Texts.Local("ui.inventory.filter_all", "All");
    }

    /// <summary>Shows the next or previous category.</summary>
    /// <param name="direction">Positive for next, negative for previous.</param>
    public void Cycle(int direction)
    {
        var categories = VisibleCategoryFilters();
        if (categories.Count == 0)
        {
            return;
        }

        var current = _filter;
        var index = -1;
        for (var candidate = 0; candidate < categories.Count; candidate++)
        {
            if (categories[candidate] == current)
            {
                index = candidate;
                break;
            }
        }

        // The first step moves from "All" to the first category; the wrapped list ends back at "All".
        var next = index + direction;
        if (index < 0)
        {
            next = direction > 0 ? 0 : categories.Count - 1;
        }

        if (next < 0 || next >= categories.Count)
        {
            Set(null);
        }
        else
        {
            Set(categories[next]);
        }
    }

    private IReadOnlyList<CryBits.Core.Ids.ContentId<ItemCategoryDefinition>> VisibleCategoryFilters()
    {
        var all = context.Content.Definitions.ItemCategories.Items;
        var list = new List<CryBits.Core.Ids.ContentId<ItemCategoryDefinition>>(all.Count);
        foreach (var definition in all)
        {
            if (definition.ShowAsFilter)
            {
                list.Add(definition.Id);
            }
        }

        list.Sort(static (left, right) => left.Value.CompareTo(right.Value));
        return list;
    }

    /// <summary>Whether an item belongs to the category shown.</summary>
    public bool Fits(ItemDefinition item)
    {
        if (_filter is not { } filter)
        {
            return true;
        }

        return item.Category is { } category
            && ItemCategoryRules.IsSameOrDescendant(context.Content.Definitions, category, filter);
    }

    private void Set(ContentId<ItemCategoryDefinition>? category)
    {
        _filter = category;
        context.Changed();
    }
}
