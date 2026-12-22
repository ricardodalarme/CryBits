using CryBits.Content.Definitions;
using CryBits.Contracts.Events;
using CryBits.Core.Math;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Inventory;
using InventoryState = CryBits.Contracts.Components.InventoryState;
using Position = CryBits.Contracts.Components.Position;
using Progression = CryBits.Contracts.Components.Progression;
using Vitals = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Effects;

/// <summary>Lowers hit points and reports the damage with the applying entity as attacker.</summary>
internal sealed class DamageEffectHandler : IEffectHandler<DamageEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, DamageEffect effect)
    {
        var world = context.World;
        if (effect.Amount <= 0 || !world.Has<Vitals>(context.Target))
        {
            return false;
        }

        var vitals = world.Read<Vitals>(context.Target);
        if (vitals.IsDead)
        {
            return false;
        }

        var remaining = Math.Max(0L, (long)vitals.Hp - effect.Amount);
        var applied = (int)(vitals.Hp - remaining);
        using (var write = world.Write<Vitals>(context.Target))
        {
            write.Value = vitals with { Hp = (int)remaining };
        }

        context.Events?.Emit(
            new DamageDealtEvent(context.Source, context.Target, applied, false, context.Tick.Tick));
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
        if (effect.Amount <= 0 || !world.Has<Vitals>(context.Target))
        {
            return false;
        }

        var vitals = world.Read<Vitals>(context.Target);
        var raised = Math.Min(vitals.MaxHp, (long)vitals.Hp + effect.Amount);
        if (raised != vitals.Hp)
        {
            using var write = world.Write<Vitals>(context.Target);
            write.Value = vitals with { Hp = (int)raised };
        }

        return true;
    }
}

/// <summary>Changes one vital pool by a signed amount and clamps it into its bounds.</summary>
internal sealed class ChangeVitalEffectHandler : IEffectHandler<ChangeVitalEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, ChangeVitalEffect effect)
    {
        if (effect.Amount == 0 || !Enum.IsDefined(effect.Vital) || !context.World.Has<Vitals>(context.Target))
        {
            return false;
        }

        var world = context.World;
        var vitals = world.Read<Vitals>(context.Target);
        Vitals next;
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
            using var write = world.Write<Vitals>(context.Target);
            write.Value = next;
        }

        return true;
    }
}

/// <summary>Adds an item stack into the target's inventory through the shared inventory operations.</summary>
internal sealed class GiveItemEffectHandler : IEffectHandler<GiveItemEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, GiveItemEffect effect)
    {
        var world = context.World;
        if (effect.Amount <= 0
            || !world.Has<InventoryState>(context.Target)
            || !context.Content.Definitions.Items.TryGet(effect.Item, out _))
        {
            return false;
        }

        var owner = world.Entities.Key(context.Target);
        var failure = InventoryOperations.TryAdd(
            context.Content,
            world.Read<InventoryState>(context.Target),
            effect.Item,
            effect.Amount,
            context.Reservations,
            owner,
            out var updated);

        if (failure != InventoryFailure.None)
        {
            return false;
        }

        using (var write = world.Write<InventoryState>(context.Target))
        {
            write.Value = updated;
        }

        return true;
    }
}

/// <summary>Removes an item stack from the target's inventory, all-or-nothing.</summary>
internal sealed class TakeItemEffectHandler : IEffectHandler<TakeItemEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, TakeItemEffect effect)
    {
        var world = context.World;
        if (effect.Amount <= 0
            || !world.Has<InventoryState>(context.Target)
            || !context.Content.Definitions.Items.TryGet(effect.Item, out _))
        {
            return false;
        }

        var owner = world.Entities.Key(context.Target);
        var failure = InventoryOperations.TryRemove(
            context.Content,
            world.Read<InventoryState>(context.Target),
            effect.Item,
            effect.Amount,
            context.Reservations,
            owner,
            out var updated);

        if (failure != InventoryFailure.None)
        {
            return false;
        }

        using (var write = world.Write<InventoryState>(context.Target))
        {
            write.Value = updated;
        }

        return true;
    }
}

/// <summary>Awards experience through the tick's experience fact.</summary>
internal sealed class GiveExperienceEffectHandler : IEffectHandler<GiveExperienceEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, GiveExperienceEffect effect)
    {
        if (effect.Amount <= 0
            || context.Events is null
            || !context.World.Has<Progression>(context.Target))
        {
            return false;
        }

        context.Events.Emit(new ExperienceAwardedEvent(context.Target, effect.Amount, context.Tick.Tick));
        return true;
    }
}

/// <summary>Moves the target to the effect's map tile and emits the warp fact.</summary>
internal sealed class WarpEffectHandler : IEffectHandler<WarpEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, WarpEffect effect)
    {
        var world = context.World;
        if (!world.Has<Position>(context.Target)
            || !context.Content.Maps.TryGet(effect.Map, out var map)
            || !map.Definition.Contains(effect.Position))
        {
            return false;
        }

        var from = world.Read<Position>(context.Target);
        var to = new Position(effect.Map, effect.Position.ToWorldCenter(), from.Facing);
        if (to == from)
        {
            return true;
        }

        using (var write = world.Write<Position>(context.Target))
        {
            write.Value = to;
        }

        SpatialIndexSync.Reconcile(world, context.Spatial, context.Target, from, to);
        context.Events?.Emit(
            new EntityWarpedEvent(context.Target, from.Map, to.Map, effect.Position, context.Tick.Tick));
        return true;
    }
}

/// <summary>
/// Records the application of a named status.
/// </summary>
/// <remarks>
/// Status state, stacking, and periodic effects are E07-06; until a status component exists this
/// handler validates the application seam and lets the effect system publish the applied fact.
/// </remarks>
internal sealed class ApplyStatusEffectHandler : IEffectHandler<ApplyStatusEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, ApplyStatusEffect effect) =>
        effect.DurationTicks > 0 && !string.IsNullOrWhiteSpace(effect.Status);
}

/// <summary>
/// Records the removal of a named status.
/// </summary>
/// <remarks>
/// Status state, stacking, and periodic effects are E07-06; see <see cref="ApplyStatusEffectHandler"/>.
/// </remarks>
internal sealed class RemoveStatusEffectHandler : IEffectHandler<RemoveStatusEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, RemoveStatusEffect effect) => !string.IsNullOrWhiteSpace(effect.Status);
}
