using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Server.Equipment;

/// <summary>One built-in equipment slot as a saved character carries it.</summary>
/// <param name="Slot">The built-in slot.</param>
/// <param name="Item">The equipped item, or empty when nothing is worn.</param>
public readonly record struct SavedEquipmentSlot(EquipmentSlot Slot, ContentId<ItemDefinition> Item);

/// <summary>Restores a character's worn equipment from its durable goods.</summary>
public static class CharacterEquipment
{
    /// <summary>Builds the equipment component from the saved built-in and content-defined slots.</summary>
    /// <param name="content">The pinned content.</param>
    /// <param name="saved">The saved built-in slots.</param>
    /// <param name="custom">The saved content-defined slots.</param>
    /// <param name="characterId">The character identity for the warning.</param>
    /// <param name="warn">Reports a saved slot the content no longer defines.</param>
    /// <returns>The restored equipment.</returns>
    public static EquipmentState Restore(
        ContentSnapshot content,
        ReadOnlySpan<SavedEquipmentSlot> saved,
        ReadOnlySpan<EquipmentSaveSlot> custom,
        Guid characterId,
        Action<string> warn
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(warn);

        var result = EquipmentState.Empty;
        for (var index = 0; index < saved.Length; index++)
        {
            if (!saved[index].Item.IsEmpty)
            {
                result = result.With(saved[index].Slot, new ItemStack(saved[index].Item, 1));
            }
        }

        for (var index = 0; index < custom.Length; index++)
        {
            var slot = custom[index];
            var slotIndex = EquipmentSlotCatalog.IndexOf(content.Definitions, slot.SlotKey, slot.Copy);
            if (slotIndex is < EquipmentSlotCatalog.BuiltInCapacity or >= EquipmentState.Capacity)
            {
                warn(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The saved equipment slot '{slot.SlotKey}#{slot.Copy}' of character {characterId} is no longer defined by the content and is ignored."
                    )
                );
                continue;
            }

            result = result.With(slotIndex, new ItemStack(slot.Item, 1));
        }

        return result;
    }
}
