using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.History;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Inventory;

/// <summary>
/// The authoritative inventory command system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// The system resolves <see cref="UseItem"/> requests against the entity's own components. Every
/// mutation is computed completely before a single write scope commits it, so a rejected command leaves the
/// inventory, the vitals, and the currency exactly as they were. Each accepted command performs at most
/// one write scope per touched component and never settles across ticks.
/// </para>
/// <para>
/// A consumable requires a <see cref="VitalPools"/> and an authored effect list no longer than the
/// per-item effect limit; otherwise the use is rejected before anything is removed. When it proceeds it
/// consumes exactly one unit and forwards its <see cref="ItemDefinition.Effects"/> to
/// <see cref="Effects.EffectSystem"/> as <see cref="Requests.EffectRequest"/> values in the same tick.
/// The item is removed even when a later effect is refused (for example a full inventory), because the
/// item was already used; each effect is applied atomically by the effect system. A timed status is an
/// ordinary effect handled there rather than a special potion duration.
/// <see cref="ItemDefinition.PotionExperience"/> is awarded by emitting
/// <see cref="ExperienceAwardedEvent"/>; <see cref="Progression.LevelingSystem"/>
/// consumes the fact in the PostSimulation phase of the same tick, which keeps this system from writing
/// <see cref="Progression"/> directly.
/// </para>
/// <para>
/// An equipment item is not consumed here. The system forwards an <see cref="EquipItem"/> with the
/// same client sequence to the command buffer, and
/// <see cref="Equipment.EquipmentSystem"/> resolves it later in the same phase because the graph orders
/// it after this system. That is the same-tick route the equipment contract requires, and it keeps the
/// equipment rules in one place.
/// </para>
/// <para>
/// Dropping and picking up are owned by <see cref="GroundItems.GroundItemSystem"/> in the global domain,
/// not by this system. The ground-item system validates the same actor and reservation rules,
/// performs the inventory write and the ground-entity create/destroy as one tick, and emits
/// <see cref="ItemDroppedEvent"/> and <see cref="ItemPickedUpEvent"/>. This system never consumes those
/// two command types, so a drop cannot be applied twice and a rejected command leaves the inventory
/// untouched.
/// </para>
/// <para>
/// A mutation is rejected while the acting entity is dead, while a trade offer reserves the addressed
/// slot (through <see cref="IInventoryReservationQuery"/>, which W4-J implements). An open shop window blocks
/// nothing: a sale rechecks the slot it names. A shop transaction itself is a single
/// <c>ShopSystem</c> write scope and never re-enters this system, so no inventory mutation
/// can interleave with it.
/// </para>
/// </remarks>
[System(
    Name = "rpg.inventory",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(Position),
        typeof(VitalPools),
        typeof(Shared.Combat.AttackState),
        typeof(PlayerProfile),
        typeof(ProgressionState),
        typeof(QuestLog),
        typeof(ActiveStatuses),
    ],
    Writes = [typeof(InventoryState)],
    RunsAfter = ["rpg.vitals_regen"],
    Cadence = 1
)]
public sealed class InventorySystem : ISystem
{
    private readonly IGameDay? _day;
    private readonly IInventoryReservationQuery? _reservations;
    private readonly IItemHistoryJournal? _history;
    private readonly VariableStore? _variables;
    private readonly IPartyQuery? _parties;

    /// <summary>Initializes the inventory system.</summary>
    /// <param name="reservations">
    /// The trade reservation seam, or <see langword="null"/> when W4-J is not merged. The composition
    /// root must inject the same instance into the inventory, equipment, and shop systems; a mixed set
    /// would let one system use a slot another system already reserved. W4-JKL makes this dependency
    /// required.
    /// </param>
    /// <param name="history">The item history port, or <see langword="null"/> when history is off.</param>
    /// <param name="variables">Optional variable store for item use conditions.</param>
    /// <param name="parties">Optional party query for item use conditions.</param>
    /// <param name="day">The game day, for conditions that read it.</param>
    public InventorySystem(
        IInventoryReservationQuery? reservations = null,
        IItemHistoryJournal? history = null,
        VariableStore? variables = null,
        IPartyQuery? parties = null,
        IGameDay? day = null
    )
    {
        _day = day;
        _reservations = reservations;
        _history = history;
        _variables = variables;
        _parties = parties;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        var moves = commands.Get<PlayerCommand<MoveItem>>();
        for (var index = 0; index < moves.Length; index++)
        {
            MoveItem(context, moves[index]);
        }

        var uses = commands.Get<PlayerCommand<UseItem>>();
        for (var index = 0; index < uses.Length; index++)
        {
            UseItem(context, uses[index]);

            // The forwarded equips were appended to a different typed list, so the span above stays valid.
        }
    }

    /// <summary>Moves, merges, swaps, or splits stacks without ever changing how many units exist.</summary>
    private void MoveItem(in SystemContext context, in PlayerCommand<MoveItem> command)
    {
        if (!TryGetActor(context.World, command.Actor, out var world, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (StatusRules.HasRestriction(context.Content, world, command.Actor, StatusRestriction.CannotUseItems))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.StatusPrevented);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var owner = world.Entities.Key(command.Actor);
        if (
            InventoryOperations.IsReserved(_reservations, owner, command.Command.FromSlot)
            || InventoryOperations.IsReserved(_reservations, owner, command.Command.ToSlot)
        )
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.ReservationConflict);
            return;
        }

        var inventory = world.Read<InventoryState>(command.Actor);
        var source = inventory.GetSlot(command.Command.FromSlot);
        if (source.IsEmpty || command.Command.FromSlot == command.Command.ToSlot)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (command.Command.ToSlot >= context.Content.Rules.Sizes.BagSlots)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var target = inventory.GetSlot(command.Command.ToSlot);
        var amount = Math.Min(command.Command.Amount, source.Amount);
        var room = 0;
        if (
            !target.IsEmpty
            && target.Item == source.Item
            && context.Content.Definitions.Items.TryGet(source.Item, out var definition)
            && definition.Stackable
        )
        {
            room = Math.Max(0, definition.MaxStack - target.Amount);
        }

        InventoryState next;
        if (target.IsEmpty || room > 0)
        {
            var moved = target.IsEmpty ? amount : Math.Min(amount, room);
            next = inventory.WithSlot(
                command.Command.ToSlot,
                new ItemStack(source.Item, target.IsEmpty ? moved : target.Amount + moved)
            );
            next =
                moved == source.Amount
                    ? next.ClearSlot(command.Command.FromSlot)
                    : next.WithAmount(command.Command.FromSlot, source.Amount - moved);
        }
        else if (amount == source.Amount)
        {
            next = inventory.WithSlot(command.Command.ToSlot, source).WithSlot(command.Command.FromSlot, target);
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
    private void UseItem(in SystemContext context, in PlayerCommand<UseItem> command)
    {
        if (!TryGetActor(context.World, command.Actor, out var world, out var reason))
        {
            Reject(context, command.Actor, command.Sequence, reason);
            return;
        }

        if (StatusRules.HasRestriction(context.Content, world, command.Actor, StatusRestriction.CannotUseItems))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.StatusPrevented);
            return;
        }

        if (!world.Has<InventoryState>(command.Actor))
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        var inventory = world.Read<InventoryState>(command.Actor);
        if ((uint)command.Command.InventorySlot >= InventoryState.Capacity)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.OutOfRange);
            return;
        }

        var stack = inventory.GetSlot(command.Command.InventorySlot);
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
            case ItemKind.Consumable when IsBlockedByCombat(context, world, command.Actor, definition):
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InCombat);
                return;

            case ItemKind.Consumable:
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

    private static bool IsBlockedByCombat(
        in SystemContext context,
        World world,
        EntityHandle actor,
        ItemDefinition definition
    )
    {
        var rules = context.Content.Rules.FairPlay;
        var restricted =
            !rules.UseItemsInCombat
            || (!rules.TeleportInCombat && definition.Effects.Any(static effect => effect is WarpEffect));
        return restricted && FightRules.InCombat(world, context.Tick, actor);
    }

    /// <summary>Consumes one unit, forwards its effects, and awards its experience.</summary>
    private void Consume(
        in SystemContext context,
        World world,
        in PlayerCommand<UseItem> command,
        in InventoryState inventory,
        in ItemStack stack,
        ItemDefinition definition
    )
    {
        if (!world.Has<VitalPools>(command.Actor) || definition.Effects.Length > EffectLimits.MaxEffectsPerItem)
        {
            Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
            return;
        }

        if (!definition.UseConditions.IsDefaultOrEmpty)
        {
            var condCtx = new ConditionContext(
                world,
                context.Content,
                command.Actor,
                variables: _variables,
                parties: _parties,
                random: ConditionRandom.For(context, command.Actor, command.Sequence),
                tick: context.Tick,
                day: _day
            );
            var allowed = ConditionEvaluator.EvaluateAll(in condCtx, definition.UseConditions);
            if (!allowed.Passed)
            {
                ConditionRandom.Explain(context, command.Actor, allowed.FailureReason);
                Reject(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidState);
                return;
            }
        }

        var owner = world.Entities.Key(command.Actor);
        var reserved = InventoryOperations.IsReserved(_reservations, owner, command.Command.InventorySlot);

        if (
            InventoryOperations.TryRemoveAt(
                inventory,
                command.Command.InventorySlot,
                1,
                reserved,
                out var updatedInventory
            ) != InventoryFailure.None
        )
        {
            Reject(
                context,
                command.Actor,
                command.Sequence,
                reserved ? CommandRejectionReason.ReservationConflict : CommandRejectionReason.InvalidState
            );
            return;
        }

        using (var write = world.Write<InventoryState>(command.Actor))
        {
            write.Value = updatedInventory;
        }

        ItemHistoryFacts.RecordInventoryDelta(
            in context,
            _history,
            command.Actor,
            inventory,
            updatedInventory,
            ItemHistoryReason.Use
        );

        var commands = context.Commands;
        var effects = definition.Effects;
        var experience = definition.PotionExperience;
        if (commands is not null && !effects.IsDefaultOrEmpty)
        {
            // Effects that move items can be refused as a whole, so the experience waits for them.
            if (experience > 0 && effects.Any(static effect => effect is GiveItemEffect or TakeItemEffect))
            {
                effects = effects.Add(new GiveExperienceEffect(experience));
                experience = 0;
            }

            // An item that also pays experience did something, so it is spent whatever its effects do.
            var spent =
                experience > 0
                    ? default
                    : new Requests.ConsumedItem(stack.Item, command.Command.InventorySlot, command.Sequence);
            if (!spent.Item.IsEmpty && updatedInventory.GetSlot(command.Command.InventorySlot).IsEmpty)
            {
                (_reservations as ISlotHolds)?.Hold(owner, command.Command.InventorySlot);
            }

            var action = new Requests.EffectAction(
                command.Sequence,
                ConditionGate.Volatile(definition.UseConditions),
                ConditionRandom.Seed(context, command.Actor, command.Sequence)
            );
            for (var index = 0; index < effects.Length; index++)
            {
                commands.Add(
                    new Requests.EffectRequest(command.Actor, command.Actor, effects[index], 0, spent, action)
                );
            }
        }

        var events = context.Events;
        if (events is null)
        {
            return;
        }

        var tick = context.Tick.Tick;
        events.Emit(new ItemUsedEvent(command.Actor, command.Command.InventorySlot, tick));

        if (experience > 0)
        {
            events.Emit(new ExperienceAwardedEvent(command.Actor, experience, tick));
        }
    }

    /// <summary>Forwards an equip request so the equipment system resolves it in the same phase.</summary>
    private static void ForwardEquip(in SystemContext context, in PlayerCommand<UseItem> command)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        commands.Add(
            new PlayerCommand<EquipItem>(command.Actor, command.Sequence, new EquipItem(command.Command.InventorySlot))
        );
    }

    /// <summary>Validates that the actor is alive, placed, and able to act.</summary>
    private static bool TryGetActor(
        World world,
        EntityHandle actor,
        out World resolved,
        out CommandRejectionReason reason
    )
    {
        resolved = world;
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(actor))
        {
            reason = CommandRejectionReason.UnknownTarget;
            return false;
        }

        if (world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead)
        {
            return false;
        }

        return true;
    }

    /// <summary>Emits the structured rejection fact of a command.</summary>
    private static void Reject(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
