using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.Records;

namespace CryBits.Server.Saving;

/// <summary>The stored form of the goods a character holds.</summary>
internal static class CharacterGoods
{
    /// <summary>The occupied inventory slots.</summary>
    public static ImmutableArray<InventorySlotState> Bag(InventoryState inventory)
    {
        var slots = inventory.Slots;
        var builder = ImmutableArray.CreateBuilder<InventorySlotState>(inventory.UsedSlotCount);
        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty)
            {
                builder.Add(new InventorySlotState(index, slots[index].Item, slots[index].Amount));
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>The worn built-in equipment slots.</summary>
    public static ImmutableArray<EquipmentSlotState> Worn(EquipmentState equipment)
    {
        var slots = equipment.Slots;
        var builder = ImmutableArray.CreateBuilder<EquipmentSlotState>(equipment.UsedSlotCount);
        for (var index = 0; index < EquipmentSlotCatalog.BuiltInCapacity; index++)
        {
            if (!slots[index].IsEmpty)
            {
                builder.Add(new EquipmentSlotState((EquipmentSlot)index, slots[index].Item));
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    /// The content-defined slots: the worn captured ones, and every stored one the capture does not list,
    /// because the loaded content no longer defines it.
    /// </summary>
    public static ImmutableArray<CustomEquipmentSlotState> CustomWorn(
        ImmutableArray<CustomEquipmentSlotState> stored,
        ImmutableArray<EquipmentSaveSlot> captured
    )
    {
        if (captured.IsEmpty)
        {
            return stored;
        }

        var merged = new SortedDictionary<string, CustomEquipmentSlotState>(StringComparer.Ordinal);
        foreach (var slot in stored)
        {
            merged[Slot(slot.SlotKey, slot.Copy)] = slot;
        }

        foreach (var slot in captured)
        {
            if (slot.Item.IsEmpty)
            {
                merged.Remove(Slot(slot.SlotKey, slot.Copy));
            }
            else
            {
                merged[Slot(slot.SlotKey, slot.Copy)] = new CustomEquipmentSlotState(
                    slot.SlotKey,
                    slot.Copy,
                    slot.Item
                );
            }
        }

        return [.. merged.Values];
    }

    private static string Slot(string key, int copy) => key + "#" + copy.ToString(CultureInfo.InvariantCulture);
}
