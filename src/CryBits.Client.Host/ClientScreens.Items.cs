using System.Globalization;
using System.Text;
using CryBits.Client.Host.Interface;
using CryBits.Content.Definitions;
using CryBits.Presentation.Views;

namespace CryBits.Client.Host;

/// <summary>The inventory, equipment and shop grids.</summary>
public sealed partial class ClientScreens
{
    // Shorter than the slot names, so they fit inside a square.
    private static readonly string[] EmptyPlaces = ["Hand", "Body", "Head", "Off", "Feet", "Ring"];

    private IReadOnlyList<ListEntry> InventoryRows()
    {
        var rows = new List<ListEntry>();
        if (Player?.Inventory is not { } inventory)
        {
            return rows;
        }

        // Every slot has its square, so the player sees how much room is left.
        for (var index = 0; index < inventory.Slots.Length; index++)
        {
            InventorySlotView slot = inventory[index];
            var at = index;
            if (slot.IsEmpty || !Content.Definitions.Items.TryGet(slot.Item, out var item))
            {
                rows.Add(new ListEntry(string.Empty, () => { }, new ItemSlot(null)));
                continue;
            }

            var hint = Shop is not null ? "Click to sell one"
                : item.EquipSlot is not null ? "Click to equip"
                : "Click to use";
            rows.Add(new ListEntry(
                $"{Text(item.Name)} x{slot.Amount}",
                () => UseSlot(at, slot),
                new ItemSlot(
                    item.Icon,
                    slot.Amount > 1 ? slot.Amount.ToString(CultureInfo.InvariantCulture) : string.Empty,
                    Describe(item, hint))));
        }

        return rows;
    }

    private IReadOnlyList<ListEntry> EquipmentRows()
    {
        var rows = new List<ListEntry>();
        if (Player?.Equipment is not { } equipment)
        {
            return rows;
        }

        for (var index = 0; index < equipment.Slots.Length; index++)
        {
            InventorySlotView slot = equipment[index];
            var place = (EquipmentSlot)index;
            var worn = !slot.IsEmpty && Content.Definitions.Items.TryGet(slot.Item, out var item) ? item : null;
            rows.Add(new ListEntry(
                $"{place}: {(worn is null ? "-" : Text(worn.Name))}",
                () => Send(() => _session.UnequipAsync(place)),
                worn is null
                    ? new ItemSlot(null, EmptyPlaces.ElementAtOrDefault(index) ?? string.Empty, $"{place} (empty)")
                    : new ItemSlot(worn.Icon, string.Empty, Describe(worn, "Click to take off"))));
        }

        return rows;
    }

    private IReadOnlyList<ListEntry> ShopRows() =>
        Shop is { } id && Content.Definitions.Shops.TryGet(id, out var shop)
            ? [.. shop.Items.Select(stock =>
            {
                var price = stock.BuyPrice.ToString(CultureInfo.InvariantCulture);
                var known = Content.Definitions.Items.TryGet(stock.Item, out var item);
                return new ListEntry(
                    $"{ItemName(stock.Item)}  -  {price} gold",
                    () => Send(() => _session.BuyAsync(id, stock.Item, 1)),
                    known
                        ? new ItemSlot(item!.Icon, price, Describe(item, $"Click to buy for {price} gold"))
                        : null);
            })]
            : [];

    private string Describe(ItemDefinition item, string hint)
    {
        var text = new StringBuilder(Text(item.Name));
        if (item.EquipSlot is { } place)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{place}");
        }

        foreach (var modifier in item.Modifiers)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{modifier.Amount:+0;-0} {modifier.Kind}");
        }

        foreach (var effect in item.PotionEffects)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{effect.Amount:+0;-0} {effect.Vital}");
        }

        return text.Append('\n').Append(hint).ToString();
    }
}
