using CryBits.Client.Interface;
using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Contracts.Components;

namespace CryBits.Client;

/// <summary>The dynamic content-defined vital bar bindings.</summary>
public sealed partial class ClientScreens
{
    private Func<string>? ResolveDynamicValue(string name) =>
        TryParseVitalName(name, "value", out var key)
            ? () => VitalText(key)
            : null;

    private Func<double>? ResolveDynamicPercent(string name) =>
        TryParseVitalName(name, "percent", out var key)
            ? () => VitalPercent(key)
            : null;

    private Func<bool>? ResolveDynamicFlag(string name) =>
        TryParseVitalName(name, "visible", out var key)
            ? () => TryVital(key, out _, out _)
            : null;

    private Action? ResolveDynamicAction(string name) => name switch
    {
        "rpg.inventory_filter_next" => () => CycleCategoryFilter(ItemGridKind.Inventory, 1),
        "rpg.inventory_filter_prev" => () => CycleCategoryFilter(ItemGridKind.Inventory, -1),
        "rpg.shop_filter_next" => () => CycleCategoryFilter(ItemGridKind.Shop, 1),
        "rpg.shop_filter_prev" => () => CycleCategoryFilter(ItemGridKind.Shop, -1),
        _ => null,
    };

    private IReadOnlyList<ListEntry> VitalRows()
    {
        var all = Content.Definitions.Vitals.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        var rows = new List<ListEntry>(count);
        for (var index = 0; index < count; index++)
        {
            var key = all[index].Key;
            rows.Add(new ListEntry(
                VitalText(key),
                static () => { },
                Bar: new ListBar(VitalPercent(key), all[index].Color)));
        }

        return rows;
    }

    private string VitalText(string key)
    {
        if (!TryVital(key, out var definition, out var index) || definition is null)
        {
            return string.Empty;
        }

        var current = Player?.CustomVitals?.Current(index) ?? 0;
        var maximum = Player?.CustomVitals?.Maximum(index) ?? definition.Maximum;
        return Format("ui.hud.vital", "{0} {1}/{2}", Text(definition.Name), current, maximum);
    }

    private double VitalPercent(string key)
    {
        if (!TryVital(key, out var definition, out var index) || definition is null || Player?.CustomVitals is not { } pools)
        {
            return 0;
        }

        var maximum = pools.Maximum(index);
        if (maximum <= 0)
        {
            return 0;
        }

        return Percent(pools.Current(index), maximum);
    }

    private bool TryVital(string key, out VitalDefinition? definition, out int index)
    {
        var all = Content.Definitions.Vitals.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        for (var candidate = 0; candidate < count; candidate++)
        {
            if (string.Equals(all[candidate].Key, key, StringComparison.Ordinal))
            {
                definition = all[candidate];
                index = candidate;
                return true;
            }
        }

        definition = null;
        index = -1;
        return false;
    }

    private static bool TryParseVitalName(string name, string suffix, out string key)
    {
        const string Prefix = "vital.";
        if (name.StartsWith(Prefix, StringComparison.Ordinal)
            && name.EndsWith("." + suffix, StringComparison.Ordinal))
        {
            key = name[Prefix.Length..^(suffix.Length + 1)];
            if (key.Length is > 0 and <= 32)
            {
                return true;
            }
        }

        key = string.Empty;
        return false;
    }

    private string CategoryFilterText(ItemGridKind grid)
    {
        var filter = CategoryFilterFor(grid);
        if (filter is not { } category)
        {
            return Local("ui.inventory.filter_all", "All");
        }

        return Content.Definitions.ItemCategories.TryGet(category, out var definition) && definition is not null
            ? Text(definition.Name)
            : Local("ui.inventory.filter_all", "All");
    }

    private void CycleCategoryFilter(ItemGridKind grid, int direction)
    {
        var categories = VisibleCategoryFilters();
        if (categories.Count == 0)
        {
            return;
        }

        var current = CategoryFilterFor(grid);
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

        if (next < 0)
        {
            SetCategoryFilterFor(grid, null);
        }
        else if (next >= categories.Count)
        {
            SetCategoryFilterFor(grid, null);
        }
        else
        {
            SetCategoryFilterFor(grid, categories[next]);
        }
    }

    private IReadOnlyList<CryBits.Core.Ids.ContentId<ItemCategoryDefinition>> VisibleCategoryFilters()
    {
        var all = Content.Definitions.ItemCategories.Items;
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

    private bool FitsSelectedCategory(ItemGridKind grid, ItemDefinition item)
    {
        if (CategoryFilterFor(grid) is not { } filter)
        {
            return true;
        }

        return item.Category is { } category
            && ItemCategoryRules.IsSameOrDescendant(Content.Definitions, category, filter);
    }

    private CryBits.Core.Ids.ContentId<ItemCategoryDefinition>? CategoryFilterFor(ItemGridKind grid) =>
        grid == ItemGridKind.Shop ? _shopCategoryFilter : _inventoryCategoryFilter;

    private void SetCategoryFilterFor(
        ItemGridKind grid,
        CryBits.Core.Ids.ContentId<ItemCategoryDefinition>? category)
    {
        if (grid == ItemGridKind.Shop)
        {
            _shopCategoryFilter = category;
        }
        else
        {
            _inventoryCategoryFilter = category;
        }

        Bindings.Changed();
    }
}
