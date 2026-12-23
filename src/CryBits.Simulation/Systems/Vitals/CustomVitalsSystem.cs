using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Common;
using MovementSystem = CryBits.Simulation.Systems.Movement.MovementSystem;
using CombatSystem = CryBits.Simulation.Systems.Combat.CombatSystem;
using HotbarSystemType = CryBits.Simulation.Systems.Hotbar.HotbarSystem;
using InventorySystemType = CryBits.Simulation.Systems.Inventory.InventorySystem;
using MovementComponent = CryBits.Contracts.Components.Movement;
using CombatComponent = CryBits.Contracts.Components.Combat;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Vitals;

/// <summary>
/// Regenerates and decays the game's content-defined vital pools.
/// </summary>
/// <remarks>
/// Each vital chooses its own flat amount or share of maximum per pass, its interval in ticks, and
/// separate rules while in combat, while moving and while resting. Decay runs on its own interval after
/// regeneration. A pool that gains a larger maximum never heals, and a smaller maximum clamps the current
/// value down. Everything is a pure function of the tick number, so a replay produces the same pools.
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(CustomVitals),
        typeof(VitalsComponent),
        typeof(MovementComponent),
        typeof(CombatComponent),
        typeof(ZoneTransfer),
    ],
    Writes = [typeof(CustomVitals), typeof(VitalsComponent)],
    After = [typeof(MovementSystem), typeof(CombatSystem), typeof(VitalsRegenSystem)],
    Before = [typeof(HotbarSystemType), typeof(InventorySystemType)],
    Cadence = 1)]
public sealed class CustomVitalsSystem : ISystem
{
    /// <summary>How long after its last swing or hit an entity still counts as in combat.</summary>
    public const int CombatLingerSeconds = 5;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var definitions = context.Content.Definitions.Vitals;
        if (definitions.Count == 0)
        {
            return;
        }

        var world = context.World;
        foreach (var handle in world.Query<CustomVitals>())
        {
            if (!world.Has<VitalsComponent>(handle))
            {
                continue;
            }

            if (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
            {
                continue;
            }

            var vitals = world.Read<VitalsComponent>(handle);
            if (vitals.IsDead)
            {
                continue;
            }

            var pools = world.Read<CustomVitals>(handle);
            var moving = world.Has<MovementComponent>(handle) && world.Read<MovementComponent>(handle).Moving;
            var inCombat = world.Has<CombatComponent>(handle) && InCombat(context, world.Read<CombatComponent>(handle));
            var situation = inCombat ? VitalSituation.Combat : moving ? VitalSituation.Moving : VitalSituation.Resting;

            var updated = Update(context, definitions, pools, situation, out var died, out var zeroed);
            if (updated.Equals(pools) && !died)
            {
                continue;
            }

            using (var write = world.Write<CustomVitals>(handle))
            {
                write.Value = updated;
            }

            if (died)
            {
                using var write = world.Write<VitalsComponent>(handle);
                write.Value = vitals with { Hp = 0 };
            }

            if (zeroed >= 0 && context.Events is { } events)
            {
                var definition = definitions.All[zeroed];
                events.Emit(new VitalZeroEvent(
                    handle,
                    CryBits.Core.Collections.FixedString32.From(definition.Key),
                    context.Tick.Tick));
            }
        }
    }

    private static bool InCombat(in SystemContext context, in CombatComponent combat)
    {
        var last = Math.Max(combat.LastAttackTick, combat.LastHitTick);
        return last != 0 && context.Tick.Tick.Value - last < CombatLingerSeconds * (long)context.Tick.Rate.Hertz;
    }

    private static CustomVitals Update(
        in SystemContext context,
        CryBits.Content.Catalogs.DefinitionCatalog<VitalDefinition> definitions,
        in CustomVitals pools,
        VitalSituation situation,
        out bool died,
        out int zeroed)
    {
        died = false;
        zeroed = -1;
        var all = definitions.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        var updated = default(CustomVitals);
        var tick = context.Tick.Tick.Value;
        for (var index = 0; index < CustomVitals.Capacity; index++)
        {
            if (index >= count)
            {
                updated = updated.With(index, 0, 0);
                continue;
            }

            var definition = all[index];
            var maximum = Math.Max(0, definition.Maximum);
            var before = pools.Current(index);
            var current = Math.Clamp(before, 0, maximum);
            var regen = situation switch
            {
                VitalSituation.Combat => definition.CombatRegen,
                VitalSituation.Moving => definition.MovingRegen,
                _ => definition.RestingRegen,
            };

            if (regen.IntervalTicks > 0 && tick % regen.IntervalTicks == 0)
            {
                var delta = regen.Amount + (int)((long)maximum * regen.PercentPerMille / 1000);
                if (delta != 0)
                {
                    current = Math.Clamp(current + delta, 0, maximum);
                }
            }

            if (definition.DecayIntervalTicks > 0
                && definition.DecayAmount > 0
                && tick % definition.DecayIntervalTicks == 0)
            {
                current = Math.Max(0, current - definition.DecayAmount);
            }

            if (before > 0 && current == 0)
            {
                if (definition.AtZero == VitalZeroBehaviour.Die)
                {
                    died = true;
                }

                if (zeroed < 0)
                {
                    zeroed = index;
                }
            }

            updated = updated.With(index, current, maximum);
        }

        return updated;
    }

    private enum VitalSituation : byte
    {
        Resting = 0,
        Moving = 1,
        Combat = 2,
    }
}
