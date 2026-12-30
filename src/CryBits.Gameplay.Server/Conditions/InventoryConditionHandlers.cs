using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Server.Conditions;

internal sealed class HasItemConditionHandler : IConditionHandler<HasItemCondition>
{
    public bool Evaluate(in ConditionContext context, HasItemCondition condition)
    {
        if (!context.World.Has<InventoryState>(context.Actor))
        {
            return false;
        }

        var inventory = context.World.Read<InventoryState>(context.Actor);
        long total = 0;
        for (var index = 0; index < InventoryState.Capacity; index++)
        {
            var stack = inventory.GetSlot(index);
            if (!stack.IsEmpty && stack.Item == condition.Item)
            {
                total += stack.Amount;
            }
        }

        return total >= condition.Amount;
    }
}

internal sealed class ItemEquippedConditionHandler : IConditionHandler<ItemEquippedCondition>
{
    public bool Evaluate(in ConditionContext context, ItemEquippedCondition condition)
    {
        if (!context.World.Has<EquipmentState>(context.Actor))
        {
            return false;
        }

        var equipment = context.World.Read<EquipmentState>(context.Actor);
        for (var index = 0; index < EquipmentState.Capacity; index++)
        {
            var stack = equipment.Get((EquipmentSlot)index);
            if (!stack.IsEmpty && stack.Item == condition.Item)
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class FreeBagSlotsConditionHandler : IConditionHandler<FreeBagSlotsCondition>
{
    public bool Evaluate(in ConditionContext context, FreeBagSlotsCondition condition)
    {
        if (!context.World.Has<InventoryState>(context.Actor))
        {
            return false;
        }

        var inventory = context.World.Read<InventoryState>(context.Actor);
        var free = 0;
        for (var index = 0; index < InventoryState.Capacity; index++)
        {
            if (inventory.GetSlot(index).IsEmpty)
            {
                free++;
            }
        }

        return free >= condition.Slots;
    }
}
