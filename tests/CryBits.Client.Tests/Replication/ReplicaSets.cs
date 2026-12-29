using CryBits.Client.Replication;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Replication;

/// <summary>Builds the component sets a snapshot would carry from what a test wants to see.</summary>
internal static class ReplicaSets
{
    public static ReplicaComponentSet Of(
        PositionView? position,
        AppearanceView? appearance = null,
        InventoryView? inventory = null,
        MovementView? movement = null
    ) =>
        ReplicaComponentSet.Of(
            position is { } p ? new Position(MapId.Empty, p.World, p.Facing) : null,
            appearance is { } a ? new Appearance(a.Sprite, a.Palette, a.Gender, a.Hair, a.Body, a.Look) : null,
            inventory is null ? null : Bag(inventory),
            movement is { } m
                ? new MovementState(
                    m.Heading,
                    m.Pace == MovementPace.Run ? MovementMode.Run : MovementMode.Walk,
                    0,
                    m.Moving
                )
                : null
        );

    public static ReplicaComponentSet With(this ReplicaComponentSet set, params object?[] components) =>
        new([.. set.Components, .. ReplicaComponentSet.Of(components).Components]);

    public static EquipmentState? Worn(InventoryView? worn)
    {
        if (worn is null)
        {
            return null;
        }

        var equipment = EquipmentState.Empty;
        for (var index = 0; index < worn.Slots.Length; index++)
        {
            var slot = worn.Slots[index];
            if (!slot.IsEmpty)
            {
                equipment = equipment.With(index, new ItemStack(slot.Item, slot.Amount));
            }
        }

        return equipment;
    }

    private static InventoryState Bag(InventoryView view)
    {
        var bag = InventoryState.Empty;
        for (var index = 0; index < view.Slots.Length; index++)
        {
            var slot = view.Slots[index];
            if (!slot.IsEmpty)
            {
                bag = bag.WithSlot(index, new ItemStack(slot.Item, slot.Amount));
            }
        }

        return bag;
    }
}
