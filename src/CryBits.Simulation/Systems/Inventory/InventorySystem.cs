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
/// The system resolves <see cref="UseItemCommand"/>, <see cref="DropItemCommand"/>, and
/// <see cref="PickupItemCommand"/> requests against the entity's own components. Every mutation is
/// computed completely before a single write scope commits it, so a rejected command leaves the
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
/// Dropping and picking up are rejected with a stable reason until the ground-item component lands with
/// W4-I. Removing the stack without creating the ground entity would destroy items, so the inventory is
/// left unchanged and <see cref="ItemDroppedEvent"/> is never emitted. The two seams are
/// <see cref="DropUnavailableReason"/> and <see cref="PickupUnavailableReason"/>.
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
    /// <summary>
    /// The stable reason a drop is rejected while no ground-item component exists.
    /// </summary>
    /// <remarks>
    /// W4-I adds the ground-item component and the spawn request. Until then a drop changes nothing, so
    /// the item cannot be duplicated or lost, and the client receives
    /// <see cref="CommandRejectionReason.InvalidState"/>.
    /// </remarks>
    public const CommandRejectionReason DropUnavailableReason = CommandRejectionReason.InvalidState;

    /// <summary>
    /// The stable reason a pickup is rejected while no ground-item component exists.
    /// </summary>
    /// <remarks>
    /// The command names a ground-item handle, but no entity can currently carry a ground item, so the
    /// target does not resolve. W4-I replaces this with the real ground-item lookup.
    /// </remarks>
    public const CommandRejectionReason PickupUnavailableReason = CommandRejectionReason.UnknownTarget;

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

        var uses = commands.Get<UseItemCommand>();
        for (var index = 0; index < uses.Length; index++)
        {
            UseItem(context, uses[index]);

            // The forwarded equips were appended to a different typed list, so the span above stays valid.
        }

        var drops = commands.Get<DropItemCommand>();
        for (var index = 0; index < drops.Length; index++)
        {
            Drop(context, drops[index]);
        }

        var pickups = commands.Get<PickupItemCommand>();
        for (var index = 0; index < pickups.Length; index++)
        {
            Pickup(context, pickups[index]);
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

    /// <summary>Validates a drop request and rejects it while no ground-item component exists.</summary>
    private void Drop(in SystemContext context, in DropItemCommand command)
    {
        if (!TryGetActor(context.World, command.Actor, out var world, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor) || !world.Has<Position>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (HasOpenShop(world, command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if ((uint)command.InventorySlot >= InventoryState.Capacity || command.Amount <= 0)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.OutOfRange);
            return;
        }

        var inventory = world.Read<InventoryState>(command.Actor);
        var stack = inventory.GetSlot(command.InventorySlot);
        if (stack.IsEmpty || stack.Amount < command.Amount)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var owner = world.Entities.Key(command.Actor);
        if (InventoryOperations.IsReserved(_reservations, owner, command.InventorySlot))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.ReservationConflict);
            return;
        }

        // No ground-item component exists yet (W4-I). Creating the ground entity and removing the stack
        // must be one atomic step; until then the drop is rejected and no item leaves the inventory.
        Reject(context, command.Actor, command.Sequence, DropUnavailableReason);
    }

    /// <summary>Validates a pickup request and rejects it while no ground-item component exists.</summary>
    private void Pickup(in SystemContext context, in PickupItemCommand command)
    {
        if (!TryGetActor(context.World, command.Actor, out var world, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor) || !world.Has<Position>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (HasOpenShop(world, command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (!world.Entities.IsAlive(command.GroundItem))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.UnknownTarget);
            return;
        }

        // No ground-item component exists yet (W4-I), so a live handle cannot be a ground item.
        Reject(context, command.Actor, command.Sequence, PickupUnavailableReason);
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
