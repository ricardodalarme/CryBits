using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using System.Collections.Immutable;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Inventory;

/// <summary>
/// The authoritative inventory command system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// The system resolves <see cref="UseItemCommand"/> requests against the entity's own components. Every
/// mutation is computed completely before a single write scope commits it, so a rejected command leaves the
/// inventory, the vitals, and the currency exactly as they were. Each accepted command performs at most
/// one write scope per touched component and never settles across ticks.
/// </para>
/// <para>
/// A consumable applies its instant <see cref="ItemDefinition.PotionEffects"/> and consumes exactly one
/// unit in the same tick. The W3-A contract has no persistent-effect component, so a timed effect
/// (`DurationTicks &gt; 0`) is unsupported (ADR-047): content validation rejects such content, and this
/// system defensively rejects the use without consuming the item so an unvalidated catalog cannot apply
/// a duration instantly and silently change balance. <see cref="ItemDefinition.PotionExperience"/> is
/// awarded by emitting <see cref="ExperienceAwardedEvent"/>;
/// <see cref="CryBits.Simulation.Systems.Progression.LevelingSystem"/> consumes the fact in the
/// PostSimulation phase of the same tick, which keeps this system from writing
/// <see cref="Progression"/> directly.
/// </para>
/// <para>
/// An equipment item is not consumed here. The system forwards an <see cref="EquipCommand"/> with the
/// same client sequence to the command buffer, and
/// <see cref="Equipment.EquipmentSystem"/> resolves it later in the same phase because the graph orders
/// it after this system. That is the same-tick route the equipment contract requires, and it keeps the
/// equipment rules in one place.
/// </para>
/// <para>
/// Dropping and picking up are owned by <see cref="GroundItems.GroundItemSystem"/> in the global domain,
/// not by this system. The ground-item system validates the same actor, shop, and reservation rules,
/// performs the inventory write and the ground-entity create/destroy as one tick, and emits
/// <see cref="ItemDroppedEvent"/> and <see cref="ItemPickedUpEvent"/>. This system never consumes those
/// two command types, so a drop cannot be applied twice and a rejected command leaves the inventory
/// untouched.
/// </para>
/// <para>
/// A mutation is rejected while the acting entity is dead, while a trade offer reserves the addressed
/// slot (through <see cref="IInventoryReservationQuery"/>, which W4-J implements), and -- for the ground
/// interactions -- while a shop window is open. A shop transaction itself is a single
/// <c>ShopSystem</c> write scope and never re-enters this system, so no inventory mutation
/// can interleave with it.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(ShopSession),
        typeof(Position),
        typeof(VitalsComponent),
    ],
    Writes = [typeof(InventoryState), typeof(VitalsComponent)],
    After = [typeof(Vitals.VitalsRegenSystem)],
    Cadence = 1)]
public sealed class InventorySystem : ISystem
{
    private readonly IInventoryReservationQuery? _reservations;

    /// <summary>Initializes the inventory system.</summary>
    /// <param name="reservations">
    /// The trade reservation seam, or <see langword="null"/> when W4-J is not merged. The composition
    /// root must inject the same instance into the inventory, equipment, and shop systems; a mixed set
    /// would let one system use a slot another system already reserved. W4-JKL makes this dependency
    /// required.
    /// </param>
    public InventorySystem(IInventoryReservationQuery? reservations = null) => _reservations = reservations;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        var moves = commands.Get<MoveItemCommand>();
        for (var index = 0; index < moves.Length; index++)
        {
            MoveItem(context, moves[index]);
        }

        var uses = commands.Get<UseItemCommand>();
        for (var index = 0; index < uses.Length; index++)
        {
            UseItem(context, uses[index]);

            // The forwarded equips were appended to a different typed list, so the span above stays valid.
        }

    }

    /// <summary>Moves, merges, swaps, or splits stacks without ever changing how many units exist.</summary>
    private void MoveItem(in SystemContext context, in MoveItemCommand command)
    {
        if (!TryGetActor(context.World, command.Actor, out var world, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var owner = world.Entities.Key(command.Actor);
        if (InventoryOperations.IsReserved(_reservations, owner, command.From)
            || InventoryOperations.IsReserved(_reservations, owner, command.To))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.ReservationConflict);
            return;
        }

        var inventory = world.Read<InventoryState>(command.Actor);
        var source = inventory.GetSlot(command.From);
        if (source.IsEmpty || command.From == command.To)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var target = inventory.GetSlot(command.To);
        var amount = Math.Min(command.Amount, source.Amount);
        var room = 0;
        if (!target.IsEmpty
            && target.Item == source.Item
            && context.Content.Definitions.Items.TryGet(source.Item, out var definition)
            && definition.Stackable)
        {
            room = Math.Max(0, definition.MaxStack - target.Amount);
        }

        InventoryState next;
        if (target.IsEmpty || room > 0)
        {
            var moved = target.IsEmpty ? amount : Math.Min(amount, room);
            next = inventory.WithSlot(command.To, new ItemStack(source.Item, target.IsEmpty ? moved : target.Amount + moved));
            next = moved == source.Amount
                ? next.ClearSlot(command.From)
                : next.WithAmount(command.From, source.Amount - moved);
        }
        else if (amount == source.Amount)
        {
            next = inventory.WithSlot(command.To, source).WithSlot(command.From, target);
        }
        else
        {
            // Part of a stack has nowhere to go.
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InventoryFull);
            return;
        }

        if (!next.Equals(inventory))
        {
            using var write = world.Write<InventoryState>(command.Actor);
            write.Value = next;
        }
    }

    /// <summary>Resolves one use request: consume a consumable or route equipment to the equipment system.</summary>
    private void UseItem(in SystemContext context, in UseItemCommand command)
    {
        if (!TryGetActor(context.World, command.Actor, out var world, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var inventory = world.Read<InventoryState>(command.Actor);
        if ((uint)command.InventorySlot >= InventoryState.Capacity)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.OutOfRange);
            return;
        }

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

        switch (definition.Kind)
        {
            case ItemKind.Consumable:
                if (!HasOnlyInstantEffects(definition.PotionEffects))
                {
                    Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                    return;
                }

                Consume(context, world, command, inventory, stack, definition);
                return;

            case ItemKind.Equipment when definition.EquipSlot is not null:
                ForwardEquip(context, command);
                return;

            default:
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                return;
        }
    }

    /// <summary>Determines whether every authored effect applies immediately.</summary>
    private static bool HasOnlyInstantEffects(ImmutableArray<PotionEffect> effects)
    {
        for (var index = 0; index < effects.Length; index++)
        {
            if (effects[index].DurationTicks != 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Consumes one unit, applies its effects, and awards its experience.</summary>
    private void Consume(
        in SystemContext context,
        World world,
        in UseItemCommand command,
        in InventoryState inventory,
        in ItemStack stack,
        ItemDefinition definition)
    {
        if (!world.Has<VitalsComponent>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var owner = world.Entities.Key(command.Actor);
        var reserved = InventoryOperations.IsReserved(_reservations, owner, command.InventorySlot);

        if (InventoryOperations.TryRemoveAt(inventory, command.InventorySlot, 1, reserved, out var updatedInventory)
            != InventoryFailure.None)
        {
            Reject(
                context,
                command.Actor,
                command.Sequence,
                reserved ? CommandRejectionReason.ReservationConflict : CommandRejectionReason.InvalidState);
            return;
        }

        var vitals = world.Read<VitalsComponent>(command.Actor);
        var hp = vitals.Hp;
        var mp = vitals.Mp;
        var effects = definition.PotionEffects;

        for (var index = 0; index < effects.Length; index++)
        {
            var effect = effects[index];
            if (effect.Vital == VitalKind.Hp)
            {
                hp = Clamp(hp, effect.Amount, vitals.MaxHp);
            }
            else
            {
                mp = Clamp(mp, effect.Amount, vitals.MaxMp);
            }
        }

        var updatedVitals = vitals with { Hp = hp, Mp = mp };

        using (var write = world.Write<InventoryState>(command.Actor))
        {
            write.Value = updatedInventory;
        }

        if (!updatedVitals.Equals(vitals))
        {
            using var write = world.Write<VitalsComponent>(command.Actor);
            write.Value = updatedVitals;
        }

        var events = context.Events;
        if (events is null)
        {
            return;
        }

        var tick = context.Tick.Tick;
        events.Emit(new ItemUsedEvent(command.Actor, command.InventorySlot, tick));

        if (definition.PotionExperience > 0)
        {
            events.Emit(new ExperienceAwardedEvent(command.Actor, definition.PotionExperience, tick));
        }
    }

    /// <summary>Forwards an equip request so the equipment system resolves it in the same phase.</summary>
    private static void ForwardEquip(in SystemContext context, in UseItemCommand command)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        commands.Add(new EquipCommand(command.Actor, command.Sequence, command.InventorySlot));
    }

    /// <summary>Validates that the actor is alive, placed, and able to act.</summary>
    private static bool TryGetActor(
        World world,
        EntityHandle actor,
        out World resolved,
        out CommandRejectionReason reason)
    {
        resolved = world;
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(actor))
        {
            reason = CommandRejectionReason.UnknownTarget;
            return false;
        }

        if (world.Has<VitalsComponent>(actor) && world.Read<VitalsComponent>(actor).IsDead)
        {
            return false;
        }

        return true;
    }

    /// <summary>Determines whether the entity currently has a shop window open.</summary>
    private static bool HasOpenShop(World world, EntityHandle actor) =>
        world.Has<ShopSession>(actor) && world.Read<ShopSession>(actor).IsOpen;

    /// <summary>Adds an effect amount to a current vital and clamps the result into the pool.</summary>
    private static int Clamp(int current, int amount, int maximum)
    {
        var next = (long)current + amount;
        if (next < 0)
        {
            return 0;
        }

        return next > maximum ? maximum : (int)next;
    }

    /// <summary>Emits the structured rejection fact of a command.</summary>
    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason) =>
        context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
