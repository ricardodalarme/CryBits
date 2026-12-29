using System.Globalization;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;

namespace CryBits.Client.Progression;

/// <summary>What the character wears, one square for each slot, shown in the character window.</summary>
public sealed class WornItems : ScreenPart
{
    /// <summary>The list name of the equipment grid.</summary>
    public const string EquipmentGrid = ItemGridNames.Equipment;

    private static readonly string[] EmptyPlaces = ["Wpn", "Armor", "Helm", "Shld", "Boot", "Acc"];

    private readonly ItemGrids _grids;

    /// <summary>Creates the part.</summary>
    /// <param name="context">What every window can see.</param>
    public WornItems(ScreenContext context)
        : base(context)
    {
        _grids = ItemGrids.Of(context);
        _grids.Take(ItemGridNames.Inventory, EquipmentGrid, EquipFromInventory);
        _grids.Take(EquipmentGrid, ItemGridNames.Inventory, UnequipToInventory);
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Values["hud.equipment_title"] = () => Context.Texts.Local("ui.hud.equipment_title", "Equipment");
        bindings.Lists[EquipmentGrid] = EquipmentRows;
        _grids.Declare(bindings, EquipmentGrid, ItemGridKind.Equipment, "equipment", () =>
            Context.Texts.Local("ui.equipment.hint", "Click to take off. Drop here to equip.")
        );
    }

    private List<ListEntry> EquipmentRows()
    {
        var rows = new List<ListEntry>();
        if (Context.Self?.Equipment is not { } equipment)
        {
            return rows;
        }

        var slotCount = Math.Min(
            equipment.Slots.Length,
            EquipmentSlotCatalog.BuiltInCapacity + EquipmentSlotCatalog.CustomSlotCount(Context.Content.Definitions)
        );
        for (var index = 0; index < slotCount; index++)
        {
            var slot = equipment[index];
            var placeText = ItemText.SlotName(Context, index);
            var worn = !slot.IsEmpty && Context.Content.Definitions.Items.TryGet(slot.Item, out var item) ? item : null;
            var placeIndex = index;
            void Unequip() => UnequipSlotAt(placeIndex);
            rows.Add(
                new ListEntry(
                    Context.Texts.Format(
                        "ui.equipment.row",
                        "{0}: {1}",
                        placeText,
                        worn is null ? "-" : Context.Texts.Text(worn.Name)
                    ),
                    Unequip,
                    worn is null
                        ? new ItemSlot(
                            null,
                            EmptyPlace(index),
                            Context.Texts.Format("ui.equipment.empty", "{0} (empty)", placeText),
                            IsEmpty: true
                        )
                        : new ItemSlot(
                            worn.Icon,
                            string.Empty,
                            ItemText.Describe(
                                Context,
                                worn,
                                Context.Texts.Local("ui.equipment.hint_take_off", "Click to take off")
                            ),
                            ItemLooks.Rarity(Context.Content, worn),
                            Accent: ItemLooks.Tint(Context.Content, worn)
                        ),
                    worn is null ? null : Unequip
                )
            );
        }

        return rows;
    }

    private bool EquipFromInventory(ItemGridDrop drop)
    {
        if (
            Context.Self?.Inventory is not { } inventory
            || !ItemGrids.TrySlot(inventory, drop.FromIndex, out var slot)
            || slot.IsEmpty
            || !Context.Content.Definitions.Items.TryGet(slot.Item, out var item)
        )
        {
            return false;
        }

        if (item.EquipSlot != (EquipmentSlot)drop.ToIndex)
        {
            return _grids.Refuse(
                ItemGridKind.Equipment,
                Context.Texts.Format(
                    "ui.equipment.does_not_fit",
                    "{0} does not fit that slot.",
                    Context.Texts.Text(item.Name)
                )
            );
        }

        return _grids.Equip(drop.FromIndex);
    }

    private bool UnequipToInventory(ItemGridDrop drop)
    {
        if (
            Context.Self?.Equipment is not { } equipment
            || drop.FromIndex < 0
            || drop.FromIndex >= equipment.Slots.Length
            || equipment[drop.FromIndex].IsEmpty
            || Context.Self?.Inventory is not { } inventory
            || drop.ToIndex < 0
            || drop.ToIndex >= inventory.Slots.Length
        )
        {
            return false;
        }

        return UnequipSlot((EquipmentSlot)drop.FromIndex);
    }

    private bool UnequipSlotAt(int index)
    {
        if (
            Context.Self?.Equipment is not { } equipment
            || index < 0
            || index >= equipment.Slots.Length
            || equipment[index].IsEmpty
        )
        {
            return false;
        }

        if (index < EquipmentSlotCatalog.BuiltInCapacity)
        {
            return UnequipSlot((EquipmentSlot)index);
        }

        return _grids.Send([ItemGridKind.Equipment, ItemGridKind.Inventory], () =>
            new ItemSender(Context.Session.Commands).UnequipSlotAsync(index)
        );
    }

    private bool UnequipSlot(EquipmentSlot place)
    {
        if (Context.Self?.Equipment is not { } equipment || equipment[(int)place].IsEmpty)
        {
            return false;
        }

        return _grids.Send([ItemGridKind.Equipment, ItemGridKind.Inventory], () =>
            new ItemSender(Context.Session.Commands).UnequipAsync(place)
        );
    }

    private string EmptyPlace(int index)
    {
        if (index < EquipmentSlotCatalog.BuiltInCapacity)
        {
            return index >= 0 && index < EmptyPlaces.Length
                ? Context.Texts.Local("ui.equipment.badge." + EmptyPlaces[index], EmptyPlaces[index])
                : string.Empty;
        }

        if (
            EquipmentSlotCatalog.TryGet(
                Context.Content.Definitions,
                index - EquipmentSlotCatalog.BuiltInCapacity,
                out var definition,
                out var copy
            ) && definition is not null
        )
        {
            var text = Context.Texts.Text(definition.ShortName ?? definition.Name);
            return definition.Copies > 1 ? text + (copy + 1).ToString(CultureInfo.InvariantCulture) : text;
        }

        return string.Empty;
    }
}
