using CryBits.Content.Rules;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Common;
using ProgressionComponent = CryBits.Simulation.Contracts.Components.Progression;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Progression;

/// <summary>
/// The deterministic experience and level-up system of a zone.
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
    ],
    Writes = [typeof(ProgressionComponent), typeof(VitalsComponent)],
    Cadence = 1)]
public sealed class LevelingSystem : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var events = context.Events;
        if (events is null)
        {
            return;
        }

        var awards = events.Read<ExperienceAwardedEvent>();
        if (awards.Length == 0)
        {
            return;
        }

        for (var i = 0; i < awards.Length; i++)
        {
            Award(context, awards[i].Entity, awards[i].Amount);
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
        var progression = world.Read<ProgressionComponent>(handle);
        var vitals = world.Read<VitalsComponent>(handle);

        var experience = SaturatingAdd(progression.Experience, amount);
        var level = progression.Level;
        var statPoints = progression.StatPoints;

        while (level < rules.MaxLevel && experience >= ExperienceForLevel(rules, level + 1))
        {
            level++;
            statPoints = DerivedVitals.SaturatingAdd(statPoints, rules.StatPointsPerLevel);
        }

        var leveled = level != progression.Level;
        var updatedProgression = progression with
        {
            Experience = experience,
            Level = level,
            StatPoints = statPoints,
        };

        var updatedVitals = vitals;
        if (leveled)
        {
            var profile = world.Read<PlayerProfile>(handle);
            var equipment = world.Has<EquipmentState>(handle)
                ? world.Read<EquipmentState>(handle)
                : EquipmentState.Empty;

            if (DerivedVitals.TryRecompute(
                    context.Content,
                    profile,
                    updatedProgression,
                    equipment,
                    vitals,
                    out var recomputed))
            {
                updatedVitals = recomputed;
            }
        }

        using (var write = world.Write<ProgressionComponent>(handle))
        {
            write.Value = updatedProgression;
        }

        if (!updatedVitals.Equals(vitals))
        {
            using var write = world.Write<VitalsComponent>(handle);
            write.Value = updatedVitals;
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

    /// <summary>Evaluates the accumulated experience threshold of one level.</summary>
    /// <param name="rules">The progression tunables that define the curve.</param>
    /// <param name="level">The level whose accumulated threshold is required. Must be positive.</param>
    /// <returns>The accumulated experience needed to reach <paramref name="level"/>.</returns>
    /// <remarks>
    /// The recurrence mirrors <see cref="ProgressionRules.ExperienceToReachMaxLevel"/>:
    /// <c>threshold(1) = BaseExperience</c> and
    /// <c>threshold(n + 1) = threshold(n) * (1000 + growth) / 1000</c> with truncating division.
    /// Saturation replaces the checked overflow so an extreme growth factor still yields a usable
    /// threshold instead of aborting a tick.
    /// </remarks>
    private static long ExperienceForLevel(in ProgressionRules rules, int level)
    {
        if (level <= 1)
        {
            return rules.BaseExperience;
        }

        var required = (long)rules.BaseExperience;
        var factor = 1000L + rules.ExperienceGrowthPerMille;

        for (var current = 1; current < level; current++)
        {
            if (required > long.MaxValue / factor)
            {
                return long.MaxValue;
            }

            required = required * factor / 1000;
        }

        return required;
    }

    /// <summary>Adds two values, saturating at <see cref="long.MaxValue"/>.</summary>
    private static long SaturatingAdd(long left, long right) =>
        left > long.MaxValue - right ? long.MaxValue : left + right;
}
