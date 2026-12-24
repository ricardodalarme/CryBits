using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Inventory;
using ProgressionComponent = CryBits.Contracts.Components.Progression;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Progression;

/// <summary>
/// The deterministic experience, level-up, and stat allocation system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// The system reads the experience facts of the previous phase from the event buffer and applies them in
/// emission order. The producer decides who receives how much; kills are shared and applied by
/// <see cref="Death.DeathSystem"/>. Experience is an accumulated <see cref="long"/> total, so a level-up compares the
/// total against the threshold of the next level and never subtracts, which keeps the arithmetic
/// unambiguous and saturating.
/// </para>
/// <para>
/// A level-up adds the configured stat points, recomputes the maximum vital pools from the class base,
/// the allocated attributes, and the equipment modifiers, clamps the current pools into the new maxima,
/// and emits one <see cref="LevelUpEvent"/> per level. <see cref="EquipmentState"/> is read whenever the
/// entity owns it, so the recompute can never drop a bonus that equipping granted (ADR-045). The maximum
/// level of <see cref="ProgressionRules.MaxLevel"/> is enforced, and every multiplication saturates
/// instead of overflowing the <see cref="long"/> range.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.PostSimulation,
    Reads = [
        typeof(ProgressionComponent),
        typeof(VitalsComponent),
        typeof(PlayerProfile),
        typeof(EquipmentState),
        typeof(InventoryState),
        typeof(PendingLevelReward),
    ],
    Writes = [typeof(ProgressionComponent), typeof(VitalsComponent), typeof(InventoryState), typeof(PendingLevelReward)],
    Cadence = 1)]
public sealed class LevelingSystem : ISystem
{
    private readonly IInventoryReservationQuery? _reservations;
    private readonly List<CryBits.Core.Ids.EntityHandle> _owed = [];

    /// <summary>Creates the system for a game without trading.</summary>
    public LevelingSystem()
    {
    }

    /// <summary>Creates the system.</summary>
    /// <param name="reservations">
    /// The trade reservation seam consulted when a level reward adds items, or <see langword="null"/> when
    /// no trade domain reserves slots.
    /// </param>
    public LevelingSystem(IInventoryReservationQuery? reservations) => _reservations = reservations;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (context.Commands is { } commands)
        {
            var allocations = commands.Get<AllocateStatCommand>();
            for (var i = 0; i < allocations.Length; i++)
            {
                Allocate(context, allocations[i]);
            }
        }

        if (context.Events is { } events)
        {
            var awards = events.Read<ExperienceAwardedEvent>();
            for (var i = 0; i < awards.Length; i++)
            {
                Award(context, awards[i].Entity, awards[i].Amount);
            }
        }

        PayOwed(context);
    }

    /// <summary>Retries the rewards that did not fit when their level was reached.</summary>
    private void PayOwed(in SystemContext context)
    {
        _owed.Clear();
        foreach (var handle in context.World.Query<PlayerProfile, PendingLevelReward>())
        {
            if (context.World.Read<PendingLevelReward>(handle).Level > 0)
            {
                _owed.Add(handle);
            }
        }

        foreach (var handle in _owed)
        {
            LevelRewards.Deliver(context, handle, _reservations);
        }
    }

    /// <summary>Spends one stat point of a living player and recomputes the derived vitals.</summary>
    private static void Allocate(in SystemContext context, in AllocateStatCommand command)
    {
        var world = context.World;
        var handle = command.Actor;
        if (!world.Entities.IsAlive(handle)
            || !world.Has<ProgressionComponent>(handle)
            || !world.Has<VitalsComponent>(handle)
            || !world.Has<PlayerProfile>(handle))
        {
            return;
        }

        var progression = world.Read<ProgressionComponent>(handle);
        var vitals = world.Read<VitalsComponent>(handle);
        if (progression.StatPoints <= 0 || vitals.IsDead)
        {
            context.Events?.Emit(new CommandRejectedEvent(
                handle,
                command.Sequence,
                CommandRejectionReason.InvalidState,
                context.Tick.Tick));
            return;
        }

        if (command.StatKey is { } statKey)
        {
            AllocateNamed(context, world, handle, command, progression, vitals, statKey);
            return;
        }

        var spent = progression with { StatPoints = progression.StatPoints - 1 };
        spent = command.Attribute switch
        {
            AttributeKind.Strength => spent with { Strength = DerivedVitals.SaturatingAdd(spent.Strength, 1) },
            AttributeKind.Endurance => spent with { Endurance = DerivedVitals.SaturatingAdd(spent.Endurance, 1) },
            AttributeKind.Intelligence => spent with { Intelligence = DerivedVitals.SaturatingAdd(spent.Intelligence, 1) },
            AttributeKind.Agility => spent with { Agility = DerivedVitals.SaturatingAdd(spent.Agility, 1) },
            AttributeKind.Will => spent with { Will = DerivedVitals.SaturatingAdd(spent.Will, 1) },
            _ => progression,
        };

        using (var write = world.Write<ProgressionComponent>(handle))
        {
            write.Value = spent;
        }

        Recompute(context, world, handle, spent, vitals);
    }

    private static void AllocateNamed(
        in SystemContext context,
        World world,
        CryBits.Core.Ids.EntityHandle handle,
        in AllocateStatCommand command,
        in ProgressionComponent progression,
        in VitalsComponent vitals,
        string statKey)
    {
        var stats = context.Content.Definitions.Stats;
        var all = stats.All;
        var index = -1;
        for (var candidate = 0; candidate < all.Length && candidate < StatValues.Capacity; candidate++)
        {
            if (string.Equals(all[candidate].Key, statKey, StringComparison.Ordinal))
            {
                index = candidate;
                break;
            }
        }

        if (index < 0 || !all[index].Spendable || all[index].IsDerived)
        {
            context.Events?.Emit(new CommandRejectedEvent(
                handle,
                command.Sequence,
                CommandRejectionReason.InvalidState,
                context.Tick.Tick));
            return;
        }

        var equipment = world.Has<EquipmentState>(handle)
            ? world.Read<EquipmentState>(handle)
            : EquipmentState.Empty;
        var effective = DerivedVitals.ResolveCustomStats(
            context.Content,
            progression,
            equipment,
            world.Read<PlayerProfile>(handle));
        if (effective.Get(index) >= all[index].Maximum)
        {
            context.Events?.Emit(new CommandRejectedEvent(
                handle,
                command.Sequence,
                CommandRejectionReason.InvalidState,
                context.Tick.Tick));
            return;
        }

        var next = progression with
        {
            StatPoints = progression.StatPoints - 1,
            CustomStats = progression.CustomStats.With(index, progression.CustomStats.Get(index) + 1),
        };
        using (var write = world.Write<ProgressionComponent>(handle))
        {
            write.Value = next;
        }

        Recompute(context, world, handle, next, vitals);
    }

    /// <summary>Re-derives the maximum vital pools after the progression of a player changed.</summary>
    private static void Recompute(
        in SystemContext context,
        World world,
        CryBits.Core.Ids.EntityHandle handle,
        in ProgressionComponent progression,
        in VitalsComponent vitals)
    {
        var equipment = world.Has<EquipmentState>(handle)
            ? world.Read<EquipmentState>(handle)
            : EquipmentState.Empty;

        if (DerivedVitals.TryRecompute(
                context.Content,
                world.Read<PlayerProfile>(handle),
                progression,
                equipment,
                vitals,
                out var updated)
            && !updated.Equals(vitals))
        {
            using var write = world.Write<VitalsComponent>(handle);
            write.Value = updated;
        }
    }

    /// <summary>
    /// Applies one experience award to a player. Ignores a non-positive amount and an entity that is not
    /// a player.
    /// </summary>
    /// <remarks>
    /// A producer that runs in the same phase as this system calls this directly, because the event it
    /// emits only becomes readable in the next phase.
    /// </remarks>
    internal static void Award(in SystemContext context, CryBits.Core.Ids.EntityHandle handle, long amount)
    {
        var world = context.World;
        if (amount <= 0
            || !world.Entities.IsAlive(handle)
            || !world.Has<ProgressionComponent>(handle)
            || !world.Has<VitalsComponent>(handle)
            || !world.Has<PlayerProfile>(handle))
        {
            return;
        }

        Apply(context, world, handle, amount, context.Content.Rules.Progression);
    }

    /// <summary>Applies one award: accumulates experience, levels up, and recomputes derived vitals.</summary>
    private static void Apply(
        in SystemContext context,
        World world,
        CryBits.Core.Ids.EntityHandle handle,
        long amount,
        in ProgressionRules rules)
    {
        context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(handle).Class, out var definition);
        var perLevel = definition?.StatPointsPerLevel ?? rules.StatPointsPerLevel;
        var progression = world.Read<ProgressionComponent>(handle);
        var vitals = world.Read<VitalsComponent>(handle);

        var experience = SaturatingAdd(progression.Experience, amount);
        var level = progression.Level;
        var statPoints = progression.StatPoints;

        while (level < rules.MaxLevel && experience >= ExperienceCurve.ExperienceForLevel(rules, definition, level + 1))
        {
            level++;
            statPoints = DerivedVitals.SaturatingAdd(statPoints, perLevel);
        }

        var leveled = level != progression.Level;
        var updatedProgression = progression with
        {
            Experience = experience,
            Level = level,
            StatPoints = statPoints,
        };

        using (var write = world.Write<ProgressionComponent>(handle))
        {
            write.Value = updatedProgression;
        }

        if (leveled)
        {
            Recompute(context, world, handle, updatedProgression, vitals);
            if (definition is not null)
            {
                LevelRewards.Owe(context, handle, definition, progression.Level, level);
            }
        }

        if (!leveled)
        {
            return;
        }

        var events = context.Events;
        if (events is null)
        {
            return;
        }

        for (var reached = progression.Level + 1; reached <= level; reached++)
        {
            events.Emit(new LevelUpEvent(handle, reached, context.Tick.Tick));
        }
    }

    /// <summary>Adds two values, saturating at <see cref="long.MaxValue"/>.</summary>
    private static long SaturatingAdd(long left, long right) =>
        left > long.MaxValue - right ? long.MaxValue : left + right;
}
