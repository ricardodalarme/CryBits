using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Stats;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>Lowers hit points and reports the damage with the applying entity as attacker.</summary>
internal sealed class DamageEffectHandler : IEffectHandler<DamageEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, DamageEffect effect)
    {
        var world = context.World;
        if (effect.Amount <= 0 || !world.Has<VitalPools>(context.Target))
        {
            return false;
        }

        var vitals = world.Read<VitalPools>(context.Target);
        if (vitals.IsDead)
        {
            return false;
        }

        // Effects between players obey the same rule as swords.
        if (
            !FightRules.MayHurt(
                context.Content,
                world,
                context.Tick,
                context.Source,
                context.Target,
                context.Parties,
                out _,
                context.Places
            )
        )
        {
            return false;
        }

        // Effects share the damage pipeline with swords: resistances, shields, invulnerability and
        // fair play apply, but periodic and effect damage never rolls to miss, so it starts no chain.
        var input = DamageResolver.CreateInput(
            context.Content,
            world,
            context.Source,
            context.Target,
            effect.Amount,
            effect.DamageType,
            periodic: true
        );
        var result = DamageResolver.ResolveFixed(in input, context.Content.Rules.Combat);
        var removed = DamageResolver.ApplyToTarget(world, context.Target, in result);

        FightRules.RecordHit(context.Content, world, context.Tick, context.Source, context.Target);

        // Effect damage reports the hit points it removed, not the overkill.
        var applied = result with { FinalDamage = removed };
        var credit = FightRules.Credit(world, context.Source);
        DamageResolver.Emit(
            context.Events,
            context.Source,
            context.Target,
            context.Tick.Tick,
            in applied,
            DamageSource.Effect,
            credit == context.Source ? null : credit
        );
        return true;
    }
}

/// <summary>Restores hit points up to the target's maximum.</summary>
internal sealed class HealEffectHandler : IEffectHandler<HealEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, HealEffect effect)
    {
        var world = context.World;
        if (effect.Amount <= 0 || !world.Has<VitalPools>(context.Target))
        {
            return false;
        }

        var vitals = world.Read<VitalPools>(context.Target);
        var raised = Math.Min(vitals.MaxHp, (long)vitals.Hp + effect.Amount);
        if (raised != vitals.Hp)
        {
            using var write = world.Write<VitalPools>(context.Target);
            write.Value = vitals with { Hp = (int)raised };
        }

        var healCredit = FightRules.Credit(world, context.Source);
        DamageResolver.EmitHeal(
            context.Events,
            context.Source,
            context.Target,
            context.Tick.Tick,
            (int)Math.Max(0, raised - vitals.Hp),
            healCredit == context.Source ? null : healCredit
        );
        FightRules.RecordAid(world, context.Tick, context.Source, context.Target);
        return true;
    }
}

/// <summary>Changes one vital pool by a signed amount and clamps it into its bounds.</summary>
internal sealed class ChangeVitalEffectHandler : IEffectHandler<ChangeVitalEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, ChangeVitalEffect effect)
    {
        if (effect.Amount == 0 || !Enum.IsDefined(effect.Vital) || !context.World.Has<VitalPools>(context.Target))
        {
            return false;
        }

        var world = context.World;
        // Taking health is damage and taking mana is an attack too: both obey the fight rules.
        if (effect.Amount < 0)
        {
            if (effect.Vital == VitalKind.Hp)
            {
                return new DamageEffectHandler().Apply(
                    context,
                    new DamageEffect((int)Math.Min(int.MaxValue, -(long)effect.Amount))
                );
            }

            if (
                !FightRules.MayHurt(
                    context.Content,
                    world,
                    context.Tick,
                    context.Source,
                    context.Target,
                    context.Parties,
                    out _,
                    context.Places
                )
            )
            {
                return false;
            }
        }

        var vitals = world.Read<VitalPools>(context.Target);
        VitalPools next;
        if (effect.Vital == VitalKind.Hp)
        {
            var value = Math.Clamp((long)vitals.Hp + effect.Amount, 0, vitals.MaxHp);
            next = vitals with { Hp = (int)value };
        }
        else
        {
            var value = Math.Clamp((long)vitals.Mp + effect.Amount, 0, vitals.MaxMp);
            next = vitals with { Mp = (int)value };
        }

        if (!next.Equals(vitals))
        {
            using var write = world.Write<VitalPools>(context.Target);
            write.Value = next;
        }

        if (effect.Vital == VitalKind.Hp)
        {
            DamageResolver.EmitHeal(
                context.Events,
                context.Source,
                context.Target,
                context.Tick.Tick,
                next.Hp - vitals.Hp
            );
        }

        if (effect.Amount < 0)
        {
            FightRules.RecordHit(context.Content, world, context.Tick, context.Source, context.Target);
        }
        else
        {
            FightRules.RecordAid(world, context.Tick, context.Source, context.Target);
        }

        return true;
    }
}

/// <summary>Refills hit points and magic points.</summary>
internal sealed class FullRestoreEffectHandler : IEffectHandler<FullRestoreEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, FullRestoreEffect effect)
    {
        var world = context.World;
        if (!world.Has<VitalPools>(context.Target))
        {
            return false;
        }

        var vitals = world.Read<VitalPools>(context.Target);
        if (vitals.Hp < vitals.MaxHp || vitals.Mp < vitals.MaxMp)
        {
            using var write = world.Write<VitalPools>(context.Target);
            write.Value = vitals with { Hp = vitals.MaxHp, Mp = vitals.MaxMp };
        }

        FightRules.RecordAid(world, context.Tick, context.Source, context.Target);
        return true;
    }
}

/// <summary>Damages the target and heals the user by a share of the damage actually dealt.</summary>
internal sealed class DrainEffectHandler : IEffectHandler<DrainEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, DrainEffect effect)
    {
        var world = context.World;
        if (effect.Amount <= 0 || context.Source == context.Target || !world.Has<VitalPools>(context.Target))
        {
            return false;
        }

        var before = world.Read<VitalPools>(context.Target).Hp;
        if (!new DamageEffectHandler().Apply(context, new DamageEffect(effect.Amount)))
        {
            return false;
        }

        var dealt = before - world.Read<VitalPools>(context.Target).Hp;
        var healed = (long)dealt * effect.HealPercent / 100;
        if (healed <= 0 || context.Source.IsNone || !world.Has<VitalPools>(context.Source))
        {
            return true;
        }

        var user = world.Read<VitalPools>(context.Source);
        var restored = (int)Math.Min(user.MaxHp, user.Hp + healed);
        using (var write = world.Write<VitalPools>(context.Source))
        {
            write.Value = user with { Hp = restored };
        }

        DamageResolver.EmitHeal(context.Events, context.Source, context.Source, context.Tick.Tick, restored - user.Hp);
        return true;
    }
}

/// <summary>Brings a dead target back with a share of its hit points.</summary>
internal sealed class ReviveEffectHandler : IEffectHandler<ReviveEffect>
{
    /// <inheritdoc />
    public bool ReachesDead => true;

    /// <inheritdoc />
    public bool Apply(EffectContext context, ReviveEffect effect)
    {
        var world = context.World;
        if (!world.Has<VitalPools>(context.Target))
        {
            return false;
        }

        var vitals = world.Read<VitalPools>(context.Target);
        if (!vitals.IsDead || vitals.MaxHp <= 0)
        {
            return false;
        }

        var hp = Math.Max(1, (long)vitals.MaxHp * effect.HpPercent / 100);
        using var write = world.Write<VitalPools>(context.Target);
        write.Value = vitals with { Hp = (int)Math.Min(vitals.MaxHp, hp) };
        return true;
    }
}
