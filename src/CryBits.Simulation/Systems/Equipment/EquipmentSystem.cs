using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Inventory;
using InventorySystemType = CryBits.Simulation.Systems.Inventory.InventorySystem;
using CombatComponent = CryBits.Contracts.Components.Combat;
using ProgressionComponent = CryBits.Contracts.Components.Progression;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Equipment;

/// <summary>
/// The authoritative equipment command system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// The system resolves <see cref="EquipCommand"/> and <see cref="UnequipCommand"/> requests. Equipping
/// validates the source slot, the item identity, the item kind, the authored class requirement, and the
/// trade reservation, then builds the complete next inventory and equipment values before it writes
/// either one. The previously worn item returns to the emptied source slot, so the swap is atomic: a
/// rejection leaves both components exactly as they were.
/// </para>
/// <para>
/// When the source stack holds more than one unit and the destination already holds an item, the source
/// slot cannot hold both stacks. The previous item then moves to the first unreserved free slot; if no
/// such slot exists the equip is rejected with <see cref="CommandRejectionReason.InventoryFull"/> and
/// nothing changes.
/// </para>
/// <para>
/// Unequipping returns the whole worn stack to the first unreserved free inventory slot. When the
/// inventory has no free slot, the command is rejected and both components stay unchanged.
/// </para>
/// <para>
/// Every successful transition recomputes the derived maximum vitals from the class base, the allocated
/// attributes, and the modifiers of the new equipment through <c>DerivedVitals.TryRecompute</c>,
/// then clamps the current pools into the new maxima and emits <see cref="ItemEquippedEvent"/> or
/// <see cref="ItemUnequippedEvent"/>.
/// </para>
/// <para>
/// Two-handed conflicts are not modelled. <see cref="ItemDefinition"/> carries no two-handed flag and
/// <see cref="EquipmentSlot"/> treats the weapon, shield, armor, helmet, boots, and accessory slots as
/// independent, so there is no authored rule this system could enforce. When content adds the flag, the
/// rejection belongs here, before any write.
/// </para>
/// <para>
/// A request is rejected while the acting entity is dead, while a trade offer reserves the source slot,
/// and when the item does not belong to the acting entity. The system never reads the item from the
/// client: the equipment slot comes from the definition, never from the request.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(PlayerProfile),
        typeof(ProgressionComponent),
        typeof(VitalsComponent),
        typeof(CombatComponent),
    ],
    Writes = [typeof(InventoryState), typeof(EquipmentState), typeof(VitalsComponent)],
    After = [typeof(InventorySystemType)],
    Cadence = 1)]
public sealed class EquipmentSystem : ISystem
{
    private readonly IInventoryReservationQuery? _reservations;

    /// <summary>Initializes the equipment system.</summary>
    /// <param name="reservations">
    /// The trade reservation seam, or <see langword="null"/> when W4-J is not merged.
    /// </param>
    public EquipmentSystem(IInventoryReservationQuery? reservations = null) => _reservations = reservations;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        var equips = commands.Get<EquipCommand>();
        for (var index = 0; index < equips.Length; index++)
        {
            Equip(context, equips[index]);
        }

        var unequips = commands.Get<UnequipCommand>();
        for (var index = 0; index < unequips.Length; index++)
        {
            Unequip(context, unequips[index]);
        }
    }

    /// <summary>Resolves one equip request as an atomic inventory-to-equipment swap.</summary>
    private void Equip(in SystemContext context, in EquipCommand command)
    {
        var world = context.World;

        if (!TryGetActor(world, command.Actor, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (!context.Content.Rules.FairPlay.EquipInCombat
            && FightRules.InCombat(world, context.Tick, command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InCombat);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor) || !world.Has<EquipmentState>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if ((uint)command.InventorySlot >= InventoryState.Capacity)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.OutOfRange);
            return;
        }

        var inventory = world.Read<InventoryState>(command.Actor);
        var stack = inventory.GetSlot(command.InventorySlot);

        if (stack.IsEmpty)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (!context.Content.Definitions.Items.TryGet(stack.Item, out var definition))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (definition.Kind != ItemKind.Equipment)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (!world.Has<PlayerProfile>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var profile = world.Read<PlayerProfile>(command.Actor);
        if (definition.RequiredClass is { } required && !required.Equals(profile.Class))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.Unauthorized);
            return;
        }

        var owner = world.Entities.Key(command.Actor);
        if (InventoryOperations.IsReserved(_reservations, owner, command.InventorySlot))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.ReservationConflict);
            return;
        }

        var equipment = world.Read<EquipmentState>(command.Actor);
        var progression = world.Has<ProgressionComponent>(command.Actor)
            ? world.Read<ProgressionComponent>(command.Actor)
            : new ProgressionComponent(0, 1, 0, 0, 0, 0, 0, 0);
        if (!TryDestination(context, definition, profile, progression, equipment, out var destination, out var refusal))
        {
            Reject(context, command.Actor, command.Sequence, refusal);
            return;
        }

        var previous = equipment.Get(destination);

        var nextInventory = stack.Amount == 1
            ? inventory.ClearSlot(command.InventorySlot)
            : inventory.WithAmount(command.InventorySlot, stack.Amount - 1);
        var nextEquipment = equipment.With(destination, new ItemStack(stack.Item, 1));
        if (BreaksRequirement(context.Content, profile, progression, equipment, nextEquipment))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.RequirementNotMet);
            return;
        }

        if (!previous.IsEmpty)
        {
            if (stack.Amount == 1)
            {
                nextInventory = nextInventory.WithSlot(command.InventorySlot, previous);
            }
            else
            {
                var free = InventoryOperations.FindFreeSlot(nextInventory, _reservations, owner);
                if (free < 0)
                {
                    Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InventoryFull);
                    return;
                }

                nextInventory = nextInventory.WithSlot(free, previous);
            }
        }

        var hasVitals = world.Has<VitalsComponent>(command.Actor);
        var vitals = hasVitals ? world.Read<VitalsComponent>(command.Actor) : default;
        var nextVitals = hasVitals ? Recompute(context, world, command.Actor, nextEquipment, vitals) : default;

        if (!nextInventory.Equals(inventory))
        {
            using var write = world.Write<InventoryState>(command.Actor);
            write.Value = nextInventory;
        }

        if (!nextEquipment.Equals(equipment))
        {
            using var write = world.Write<EquipmentState>(command.Actor);
            write.Value = nextEquipment;
        }

        if (hasVitals && !nextVitals.Equals(vitals))
        {
            using var write = world.Write<VitalsComponent>(command.Actor);
            write.Value = nextVitals;
        }

        context.Events?.Emit(new ItemEquippedEvent(command.Actor, EventSlot(destination), context.Tick.Tick));
    }

    private static bool TryDestination(
        in SystemContext context,
        ItemDefinition definition,
        in PlayerProfile profile,
        in ProgressionComponent progression,
        in EquipmentState equipment,
        out int destination,
        out CommandRejectionReason refusal)
    {
        destination = -1;
        refusal = CommandRejectionReason.InvalidState;
        if (definition.EquipSlotId is { } customId)
        {
            if (!EquipmentSlotCatalog.TryRange(context.Content.Definitions, customId, out var first, out var copies))
            {
                return false;
            }

            if (context.Content.Definitions.EquipmentSlots.TryGet(customId, out var slotDefinition))
            {
                if (slotDefinition is null
                    || !ItemCategoryRules.Fits(
                        context.Content.Definitions,
                        slotDefinition.Categories,
                        definition.Category))
                {
                    return false;
                }
            }

            destination = first;
            for (var index = 0; index < copies; index++)
            {
                if (equipment.Get(first + index).IsEmpty)
                {
                    destination = first + index;
                    break;
                }
            }

            // The item leaving the slot does not count toward what the slot asks.
            if (slotDefinition is not null
                && (progression.Level < slotDefinition.RequiredLevel
                    || !MeetsRequiredStat(
                        context.Content,
                        profile,
                        progression,
                        equipment.With(destination, ItemStack.Empty),
                        slotDefinition)))
            {
                refusal = CommandRejectionReason.RequirementNotMet;
                return false;
            }

            return true;
        }

        if (definition.EquipSlot is not { } slot)
        {
            return false;
        }

        destination = (int)slot;
        return destination < EquipmentState.Capacity;
    }

    private static bool MeetsRequiredStat(
        ContentSnapshot content,
        in PlayerProfile profile,
        in ProgressionComponent progression,
        in EquipmentState equipment,
        EquipmentSlotDefinition slot)
    {
        if (slot.RequiredStatKey is not { } key)
        {
            return true;
        }

        if (BuiltInStats.IsBuiltIn(key))
        {
            if (!DerivedVitals.TryResolveAttributes(content, profile, progression, equipment, out var attributes))
            {
                return false;
            }

            var value = key switch
            {
                "strength" => attributes.Strength,
                "endurance" => attributes.Endurance,
                "intelligence" => attributes.Intelligence,
                "agility" => attributes.Agility,
                "will" => attributes.Will,
                _ => 0,
            };
            return value >= slot.RequiredStatValue;
        }

        var all = content.Definitions.Stats.All;
        var count = Math.Min(all.Length, StatValues.Capacity);
        var index = -1;
        for (var candidate = 0; candidate < count; candidate++)
        {
            if (string.Equals(all[candidate].Key, key, StringComparison.Ordinal))
            {
                index = candidate;
                break;
            }
        }

        if (index < 0)
        {
            return false;
        }

        var stats = DerivedVitals.ResolveCustomStats(content, progression, equipment, profile);
        return stats.Get(index) >= slot.RequiredStatValue;
    }

    /// <summary>
    /// Whether a change takes away the stat that a slot asks of an item which stays worn. A requirement that
    /// was already unmet, for example after a content change, does not block anything.
    /// </summary>
    private static bool BreaksRequirement(
        ContentSnapshot content,
        in PlayerProfile profile,
        in ProgressionComponent progression,
        in EquipmentState before,
        in EquipmentState after)
    {
        for (var index = EquipmentSlotCatalog.BuiltInCapacity; index < EquipmentState.Capacity; index++)
        {
            if (after.Get(index).IsEmpty
                || !after.Get(index).Equals(before.Get(index))
                || !EquipmentSlotCatalog.TryGet(
                    content.Definitions,
                    index - EquipmentSlotCatalog.BuiltInCapacity,
                    out var slot,
                    out _)
                || slot is null)
            {
                continue;
            }

            if (MeetsRequiredStat(content, profile, progression, before.With(index, ItemStack.Empty), slot)
                && !MeetsRequiredStat(content, profile, progression, after.With(index, ItemStack.Empty), slot))
            {
                return true;
            }
        }

        return false;
    }

    private static EquipmentSlot EventSlot(int index) =>
        index >= 0 && index < EquipmentSlotCatalog.BuiltInCapacity
            ? (EquipmentSlot)index
            : EquipmentSlot.Accessory;

    /// <summary>Resolves one unequip request, returning the worn stack to the first free slot.</summary>
    private void Unequip(in SystemContext context, in UnequipCommand command)
    {
        var world = context.World;

        if (!TryGetActor(world, command.Actor, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (!context.Content.Rules.FairPlay.EquipInCombat
            && FightRules.InCombat(world, context.Tick, command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InCombat);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor) || !world.Has<EquipmentState>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var slotIndex = command.SlotIndex == UnequipCommand.NoSlotIndex
            ? (int)command.Slot
            : command.SlotIndex;
        if ((uint)slotIndex >= EquipmentState.Capacity)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.OutOfRange);
            return;
        }

        var equipment = world.Read<EquipmentState>(command.Actor);
        var worn = equipment.Get(slotIndex);

        if (worn.IsEmpty)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var inventory = world.Read<InventoryState>(command.Actor);
        var owner = world.Entities.Key(command.Actor);
        var free = InventoryOperations.FindFreeSlot(inventory, _reservations, owner);

        if (free < 0)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InventoryFull);
            return;
        }

        var nextInventory = inventory.WithSlot(free, worn);
        var nextEquipment = equipment.With(slotIndex, ItemStack.Empty);
        if (world.Has<PlayerProfile>(command.Actor)
            && world.Has<ProgressionComponent>(command.Actor)
            && BreaksRequirement(
                context.Content,
                world.Read<PlayerProfile>(command.Actor),
                world.Read<ProgressionComponent>(command.Actor),
                equipment,
                nextEquipment))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.RequirementNotMet);
            return;
        }

        var hasVitals = world.Has<VitalsComponent>(command.Actor);
        var vitals = hasVitals ? world.Read<VitalsComponent>(command.Actor) : default;
        var nextVitals = Recompute(context, world, command.Actor, nextEquipment, vitals);

        if (!nextInventory.Equals(inventory))
        {
            using var write = world.Write<InventoryState>(command.Actor);
            write.Value = nextInventory;
        }

        if (!nextEquipment.Equals(equipment))
        {
            using var write = world.Write<EquipmentState>(command.Actor);
            write.Value = nextEquipment;
        }

        if (hasVitals && !nextVitals.Equals(vitals))
        {
            using var write = world.Write<VitalsComponent>(command.Actor);
            write.Value = nextVitals;
        }

        context.Events?.Emit(new ItemUnequippedEvent(command.Actor, EventSlot(slotIndex), context.Tick.Tick));
    }

    /// <summary>Recomputes the derived maximum vitals for a new equipment state.</summary>
    private static VitalsComponent Recompute(
        in SystemContext context,
        World world,
        EntityHandle actor,
        in EquipmentState equipment,
        in VitalsComponent current)
    {
        if (!world.Has<ProgressionComponent>(actor) || !world.Has<PlayerProfile>(actor))
        {
            return current;
        }

        var progression = world.Read<ProgressionComponent>(actor);
        var profile = world.Read<PlayerProfile>(actor);

        return DerivedVitals.TryRecompute(context.Content, profile, progression, equipment, current, out var updated)
            ? updated
            : current;
    }

    /// <summary>Validates that the actor is alive and placed.</summary>
    private static bool TryGetActor(World world, EntityHandle actor, out CommandRejectionReason reason)
    {
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(actor))
        {
            reason = CommandRejectionReason.UnknownTarget;
            return false;
        }

        return !(world.Has<VitalsComponent>(actor) && world.Read<VitalsComponent>(actor).IsDead);
    }

    /// <summary>Emits the structured rejection fact of a command.</summary>
    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason) =>
        context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
