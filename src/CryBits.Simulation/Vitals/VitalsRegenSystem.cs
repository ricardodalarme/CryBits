using CryBits.Contracts.Ai;
using CryBits.Contracts.Characters;
using CryBits.Contracts.Maps;
using CryBits.Simulation.Common;
using CryBits.Simulation.Scheduling;
using VitalsComponent = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Simulation.Vitals;

/// <summary>
/// The deterministic vital regeneration system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// Regeneration is a pure function of the tick number and the pinned <c>VitalsRules</c>: a pass runs
/// when the tick is a multiple of <c>RegenIntervalTicks</c>, which keeps tick zero due and needs no
/// <c>_lastTick</c> field. A pass adds the configured hit and magic points up to the maximum pool and
/// writes only when a value actually changes.
/// </para>
/// <para>
/// Dead characters, characters in a zone transfer, and non-player characters never regenerate. Trade
/// state does not exist in the contracts yet; W4-J adds the flag and this system extends the guard in
/// the same place instead of inventing a component here.
/// </para>
/// </remarks>
[System(
    Name = SystemNames.VitalsRegen,
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(CryBits.Contracts.Combat.AttackState),
        typeof(VitalsComponent),
        typeof(PlayerProfile),
        typeof(NpcState),
        typeof(ZoneTransfer),
    ],
    Writes = [typeof(VitalsComponent)],
    RunsAfter = [SystemNames.Movement, SystemNames.Combat],
    Cadence = 1)]
public sealed class VitalsRegenSystem : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var rules = context.Content.Rules.Vitals;
        if (rules.RegenIntervalTicks < 1)
        {
            return;
        }

        if (context.Tick.Tick.Value % rules.RegenIntervalTicks != 0)
        {
            return;
        }

        if (rules.HpPerRegen == 0 && rules.MpPerRegen == 0)
        {
            return;
        }

        var world = context.World;

        foreach (var handle in world.Query<VitalsComponent>())
        {
            if (!world.Has<PlayerProfile>(handle))
            {
                continue;
            }

            if (world.Has<NpcState>(handle))
            {
                continue;
            }

            if (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
            {
                continue;
            }

            var vitals = world.Read<VitalsComponent>(handle);
            if (vitals.IsDead
                || (!context.Content.Rules.FairPlay.RegenInCombat
                    && FightRules.InCombat(world, context.Tick, handle)))
            {
                continue;
            }

            var hp = Regenerate(vitals.Hp, rules.HpPerRegen, vitals.MaxHp);
            var mp = Regenerate(vitals.Mp, rules.MpPerRegen, vitals.MaxMp);

            if (hp == vitals.Hp && mp == vitals.Mp)
            {
                continue;
            }

            using var write = world.Write<VitalsComponent>(handle);
            write.Value = vitals with { Hp = hp, Mp = mp };
        }
    }

    /// <summary>Adds one regeneration step without exceeding the pool maximum.</summary>
    private static int Regenerate(int current, int amount, int maximum)
    {
        if (amount <= 0 || current >= maximum || maximum <= 0)
        {
            return current;
        }

        var next = (long)current + amount;
        return next > maximum ? maximum : (int)next;
    }
}
