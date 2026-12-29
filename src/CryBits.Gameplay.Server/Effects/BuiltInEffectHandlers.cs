using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Crafting;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Spells;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Movement;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>The engine's effect handlers, added through the same public route a game's effect uses.</summary>
internal static class BuiltInEffectHandlers
{
    private static readonly Lazy<EffectHandlerRegistry> Built = new(Create);

    internal static EffectHandlerRegistry Handlers => Built.Value;

    internal static void Configure(ServerBuilder server)
    {
        server
            .AddEffectHandler(new LearnSpellEffectHandler())
            .AddEffectHandler(new LearnRecipeEffectHandler())
            .AddEffectHandler(new DashEffectHandler())
            .AddEffectHandler(new DamageEffectHandler())
            .AddEffectHandler(new HealEffectHandler())
            .AddEffectHandler(new ChangeVitalEffectHandler())
            .AddEffectHandler(new GiveItemEffectHandler())
            .AddEffectHandler(new TakeItemEffectHandler())
            .AddEffectHandler(new GiveExperienceEffectHandler())
            .AddEffectHandler(new WarpEffectHandler())
            .AddEffectHandler(new SetRespawnEffectHandler(), writes: [typeof(RespawnLocation)])
            .AddEffectHandler(new ApplyStatusEffectHandler())
            .AddEffectHandler(new RemoveStatusEffectHandler())
            .AddEffectHandler(new SetVariableEffectHandler())
            .AddEffectHandler(new FullRestoreEffectHandler())
            .AddEffectHandler(new DrainEffectHandler())
            .AddEffectHandler(new ReviveEffectHandler())
            .AddEffectHandler(new GiveStatPointsEffectHandler())
            .AddEffectHandler(new ChangeClassEffectHandler())
            .AddEffectHandler(new PlayVisualEffectHandler())
            .AddEffectHandler(new ResetStatsEffectHandler())
            .AddEffectHandler(new SummonEffectHandler());
    }

    private static EffectHandlerRegistry Create()
    {
        var game = new GameBuilder();
        game.Add<DeathModule>();
        Configure(game.Part<ServerBuilder>());
        return game.Build().Part<ServerModel>().EffectHandlers;
    }
}

/// <summary>Reports that a visual effect should be shown on the target.</summary>
internal sealed class PlayVisualEffectHandler : IEffectHandler<PlayVisualEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, PlayVisualEffect effect)
    {
        var world = context.World;
        if (
            context.Events is null
            || !world.Has<Position>(context.Target)
            || !context.Content.Definitions.VisualEffects.TryGet(effect.Visual, out _)
        )
        {
            return false;
        }

        var position = world.Read<Position>(context.Target);
        context.Events.Emit(
            new VisualCueEvent(
                context.Target,
                effect.Visual,
                position.Map,
                position.World,
                context.Tick.Tick,
                context.Source
            )
        );
        return true;
    }
}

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

/// <summary>Adds an item stack into the target's inventory through the shared inventory operations.</summary>
internal sealed class GiveItemEffectHandler : IEffectHandler<GiveItemEffect>
{
    /// <inheritdoc />
    public CommandRejectionReason? Check(in EffectCheckContext context, GiveItemEffect effect)
    {
        if (
            effect.Amount <= 0
            || !context.World.Has<InventoryState>(context.Target)
            || !context.Content.Definitions.Items.TryGet(effect.Item, out _)
        )
        {
            return null;
        }

        var owner = context.World.Entities.Key(context.Target);
        return
            InventoryOperations.TryAdd(
                context.Content,
                context.Bag,
                effect.Item,
                effect.Amount,
                context.Reservations,
                owner,
                out var next
            ) == InventoryFailure.None
            ? Keep(context, next)
            : CommandRejectionReason.InventoryFull;
    }

    private static CommandRejectionReason? Keep(in EffectCheckContext context, InventoryState next)
    {
        context.Keep(next);
        return null;
    }

    /// <inheritdoc />
    public bool Apply(EffectContext context, GiveItemEffect effect)
    {
        var world = context.World;
        if (
            effect.Amount <= 0
            || !world.Has<InventoryState>(context.Target)
            || !context.Content.Definitions.Items.TryGet(effect.Item, out _)
        )
        {
            return false;
        }

        var change = context.Items.Begin(context.Change, context.Target);
        if (!change.Give(effect.Item, effect.Amount))
        {
            return false;
        }

        return context.Items.Commit(context.Change, in change, ItemHistoryReasons.Effect) == InventoryFailure.None;
    }
}

/// <summary>Removes an item stack from the target's inventory, all-or-nothing.</summary>
internal sealed class TakeItemEffectHandler : IEffectHandler<TakeItemEffect>
{
    /// <inheritdoc />
    public CommandRejectionReason? Check(in EffectCheckContext context, TakeItemEffect effect)
    {
        if (
            effect.Amount <= 0
            || !context.World.Has<InventoryState>(context.Target)
            || !context.Content.Definitions.Items.TryGet(effect.Item, out _)
        )
        {
            return null;
        }

        var owner = context.World.Entities.Key(context.Target);
        if (
            InventoryOperations.TryRemove(
                context.Content,
                context.Bag,
                effect.Item,
                effect.Amount,
                context.Reservations,
                owner,
                out var next
            ) != InventoryFailure.None
        )
        {
            return CommandRejectionReason.InvalidState;
        }

        context.Keep(next);
        return null;
    }

    /// <inheritdoc />
    public bool Apply(EffectContext context, TakeItemEffect effect)
    {
        var world = context.World;
        if (
            effect.Amount <= 0
            || !world.Has<InventoryState>(context.Target)
            || !context.Content.Definitions.Items.TryGet(effect.Item, out _)
        )
        {
            return false;
        }

        var change = context.Items.Begin(context.Change, context.Target);
        if (!change.Take(effect.Item, effect.Amount))
        {
            return false;
        }

        return context.Items.Commit(context.Change, in change, ItemHistoryReasons.Effect) == InventoryFailure.None;
    }
}

/// <summary>Awards experience through the tick's experience fact.</summary>
internal sealed class GiveExperienceEffectHandler : IEffectHandler<GiveExperienceEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, GiveExperienceEffect effect)
    {
        if (effect.Amount <= 0 || context.Events is null || !context.World.Has<ProgressionState>(context.Target))
        {
            return false;
        }

        context.Events.Emit(new ExperienceAwardedEvent(context.Target, effect.Amount, context.Tick.Tick));
        return true;
    }
}

/// <summary>Changes the target's class when the class tree and level allow it.</summary>
internal sealed class ChangeClassEffectHandler : IEffectHandler<ChangeClassEffect>
{
    /// <inheritdoc />
    public CommandRejectionReason? Check(in EffectCheckContext context, ChangeClassEffect effect) =>
        ClassChange.Allows(context.World, context.Content, context.Target, effect.ClassId)
            ? null
            : CommandRejectionReason.RequirementNotMet;

    /// <inheritdoc />
    public bool Apply(EffectContext context, ChangeClassEffect effect) =>
        ClassChange.TryApply(context.World, context.Content, context.Target, effect.ClassId);
}

/// <summary>Takes every allocated stat point back; does nothing when none were allocated.</summary>
internal sealed class ResetStatsEffectHandler : IEffectHandler<ResetStatsEffect>
{
    /// <inheritdoc />
    public CommandRejectionReason? Check(in EffectCheckContext context, ResetStatsEffect effect)
    {
        var world = context.World;
        if (!world.Has<ProgressionState>(context.Target))
        {
            return null;
        }

        var progression = world.Read<ProgressionState>(context.Target);
        return ClassChange.Refund(progression).StatPoints == progression.StatPoints
            ? CommandRejectionReason.InvalidState
            : null;
    }

    /// <inheritdoc />
    public bool Apply(EffectContext context, ResetStatsEffect effect)
    {
        var world = context.World;
        if (
            !world.Has<PlayerProfile>(context.Target)
            || !world.Has<ProgressionState>(context.Target)
            || !world.Has<VitalPools>(context.Target)
        )
        {
            return false;
        }

        var progression = world.Read<ProgressionState>(context.Target);
        var refunded = ClassChange.Refund(progression);
        if (refunded.StatPoints == progression.StatPoints)
        {
            return false;
        }

        using (var write = world.Write<ProgressionState>(context.Target))
        {
            write.Value = refunded;
        }

        ClassChange.Recompute(world, context.Content, context.Target);
        return true;
    }
}

/// <summary>Moves the target to the effect's map tile and emits the warp fact.</summary>
internal sealed class WarpEffectHandler : IEffectHandler<WarpEffect>
{
    /// <inheritdoc />
    /// <remarks>
    /// Within a zone the entity moves at once. A player warped to another zone's map is handed to the host
    /// through a committed <c>ZoneTransfer</c>, which names its destination and needs no warp on the source
    /// tile; writing <c>Position.Map</c> here would leave the source zone simulating it on a foreign map.
    /// </remarks>
    public bool Apply(EffectContext context, WarpEffect effect)
    {
        var world = context.World;
        if (
            !world.Has<Position>(context.Target)
            || !context.Content.Maps.TryGet(effect.Map, out var map)
            || !map.Definition.Contains(effect.Position)
        )
        {
            return false;
        }

        var from = world.Read<Position>(context.Target);

        // A destination nobody fits in is refused here, so what paid for the warp is kept.
        if (
            !FreeMovementKernel.Fits(
                new MapWalls(new MapCatalogCollision(context.Content.Maps), effect.Map),
                effect.Position.ToWorldCenter(),
                CharacterBody.Box
            )
        )
        {
            return false;
        }

        if (
            !context.Content.Maps.TryGet(from.Map, out var sourceMap)
            || !sourceMap.Definition.SharesZoneWith(map.Definition)
        )
        {
            // Only players move between zones.
            if (!world.Has<ZoneTransfer>(context.Target) || !world.Has<PlayerProfile>(context.Target))
            {
                return false;
            }

            using var transfer = world.Write<ZoneTransfer>(context.Target);
            transfer.Value = new ZoneTransfer(
                map.Definition.Zone,
                effect.Map,
                effect.Position,
                TransferState.Committed
            );
            return true;
        }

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
            new EntityWarpedEvent(context.Target, from.Map, to.Map, effect.Position, context.Tick.Tick)
        );
        if (context.Events is not null)
        {
            foreach (var shown in context.Content.Definitions.VisualEffects.Items)
            {
                if (shown.Moment == VisualEffectMoment.Appear)
                {
                    context.Events.Emit(
                        new VisualCueEvent(
                            context.Target,
                            shown.Id,
                            to.Map,
                            to.World,
                            context.Tick.Tick,
                            context.Target
                        )
                    );
                }
            }
        }

        return true;
    }
}

/// <summary>Records where a player returns after dying.</summary>
internal sealed class SetRespawnEffectHandler : IEffectHandler<SetRespawnEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, SetRespawnEffect effect)
    {
        if (
            !context.World.Has<PlayerProfile>(context.Target)
            || !context.Content.Maps.TryGet(effect.Map, out var map)
            || !map.Definition.Contains(effect.Position)
            || !map.Definition.Copy.IsShared
        )
        {
            return false;
        }

        return RespawnPlace.Record(context.World, context.Target, effect.Map, effect.Position);
    }
}

/// <summary>Applies a content-defined status effect to the target.</summary>
internal sealed class ApplyStatusEffectHandler : IEffectHandler<ApplyStatusEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, ApplyStatusEffect effect)
    {
        var definition = StatusRules.FindByKey(context.Content, effect.Status);
        if (definition is null)
        {
            return false;
        }

        var random = DeterministicRandom.Create(context.RandomSeed);
        var source = context.Source;
        var target = context.Target;
        List<EffectRequest>? followUps = null;
        var applied = StatusRules.TryApply(
            context.Content,
            context.World,
            context.Tick,
            source,
            target,
            definition,
            effect.DurationTicks,
            context.Parties,
            ref random,
            enqueueEffect: req => (followUps ??= []).Add(req),
            context.Events,
            out _,
            context.Places
        );

        if (!applied)
        {
            return false;
        }

        if (followUps is not null)
        {
            for (var i = 0; i < followUps.Count; i++)
            {
                context.Enqueue(followUps[i].Target, followUps[i].Effect);
            }
        }

        return true;
    }
}

/// <summary>Removes one or more active status effects by key or category.</summary>
internal sealed class RemoveStatusEffectHandler : IEffectHandler<RemoveStatusEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, RemoveStatusEffect effect)
    {
        List<EffectRequest>? followUps = null;
        var removed = StatusRules.TryRemove(
            context.Content,
            context.World,
            context.Tick.Tick,
            context.Target,
            context.Source,
            effect.Status,
            effect.Category,
            enqueueEffect: req => (followUps ??= []).Add(req),
            context.Events
        );

        if (removed && followUps is not null)
        {
            for (var i = 0; i < followUps.Count; i++)
            {
                context.Enqueue(followUps[i].Target, followUps[i].Effect);
            }
        }

        return removed;
    }
}

/// <summary>Changes a character or world variable.</summary>
internal sealed class SetVariableEffectHandler : IEffectHandler<SetVariableEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, SetVariableEffect effect)
    {
        var owner = effect.Scope switch
        {
            VariableScope.World => Guid.Empty,
            VariableScope.Character when context.World.Has<PlayerProfile>(context.Target) => context
                .World.Entities.Key(context.Target)
                .Value,
            _ => (Guid?)null,
        };
        if (context.Variables is not { } variables || owner is not { } ownerId)
        {
            return false;
        }

        return variables.ApplyOperation(
            effect.Scope,
            ownerId,
            effect.Key,
            effect.Operation,
            effect.Value,
            effect.MaxValue,
            DeterministicRandom.Create(context.RandomSeed)
        );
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

/// <summary>Grants unspent stat points.</summary>
internal sealed class GiveStatPointsEffectHandler : IEffectHandler<GiveStatPointsEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, GiveStatPointsEffect effect)
    {
        var world = context.World;
        if (effect.Amount <= 0 || !world.Has<ProgressionState>(context.Target))
        {
            return false;
        }

        var progression = world.Read<ProgressionState>(context.Target);
        using var write = world.Write<ProgressionState>(context.Target);
        write.Value = progression with
        {
            StatPoints = (int)Math.Min(int.MaxValue, (long)progression.StatPoints + effect.Amount),
        };
        return true;
    }
}

/// <summary>Teaches a player a spell; refused when they cannot learn it, so a scroll is not spent.</summary>
internal sealed class LearnSpellEffectHandler : IEffectHandler<LearnSpellEffect>
{
    /// <inheritdoc />
    public CommandRejectionReason? Check(in EffectCheckContext context, LearnSpellEffect effect)
    {
        var world = context.World;
        if (!world.Has<Spellbook>(context.Target))
        {
            return null;
        }

        if (
            SpellRules.ByKey(context.Content, effect.Spell) is { } spell
            && SpellRules.CanTeach(world, context.Target, spell)
        )
        {
            return null;
        }

        return
            SpellRules.ByKey(context.Content, effect.Spell) is { } known
            && world.Read<Spellbook>(context.Target).IndexOf(known.Id) >= 0
            ? CommandRejectionReason.AlreadyKnown
            : CommandRejectionReason.RequirementNotMet;
    }

    /// <inheritdoc />
    public bool Apply(EffectContext context, LearnSpellEffect effect)
    {
        if (
            SpellRules.ByKey(context.Content, effect.Spell) is not { } spell
            || !SpellRules.TryTeach(context.World, context.Target, spell)
        )
        {
            return false;
        }

        context.Events?.Emit(
            new ToZone<SpellEvent>(
                new SpellEvent(context.Target, EntityHandle.None, spell.Id, SpellEventKind.Learned, context.Tick.Tick)
            )
        );
        return true;
    }
}

/// <summary>Teaches a player a recipe; refused when it teaches nothing, so a scroll is not spent.</summary>
internal sealed class LearnRecipeEffectHandler : IEffectHandler<LearnRecipeEffect>
{
    /// <inheritdoc />
    public CommandRejectionReason? Check(in EffectCheckContext context, LearnRecipeEffect effect)
    {
        var world = context.World;
        if (
            !world.Has<RecipeBook>(context.Target)
            || RecipeRules.CanTeach(world, context.Content, context.Target, effect.Recipe)
        )
        {
            return null;
        }

        return world.Read<RecipeBook>(context.Target).Knows(effect.Recipe)
            ? CommandRejectionReason.AlreadyKnown
            : CommandRejectionReason.RequirementNotMet;
    }

    /// <inheritdoc />
    public bool Apply(EffectContext context, LearnRecipeEffect effect)
    {
        if (!RecipeRules.TryTeach(context.World, context.Content, context.Target, effect.Recipe))
        {
            return false;
        }

        context.Events?.Emit(new RecipeLearnedEvent(context.Target, effect.Recipe, context.Tick.Tick));
        return true;
    }
}

/// <summary>Moves a target forward, stopping before anything solid.</summary>
internal sealed class DashEffectHandler : IEffectHandler<DashEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, DashEffect effect)
    {
        var world = context.World;
        if (effect.Tiles <= 0 || !world.Has<Position>(context.Target))
        {
            return false;
        }

        // Whoever is held fast, or asked something by an event, goes nowhere.
        var views = world.Has<EventViews>(context.Target) ? world.Read<EventViews>(context.Target) : default;
        if (
            views.Prompt.IsOpen
            || StatusRules.HasRestriction(context.Content, world, context.Target, StatusRestriction.CannotMove)
        )
        {
            return false;
        }

        var position = world.Read<Position>(context.Target);
        var heading = position.Facing switch
        {
            Direction.Up => Heading.Up,
            Direction.Left => Heading.Left,
            Direction.Right => Heading.Right,
            _ => Heading.Down,
        };

        // The walls walking uses, so a dash ends where a walk could.
        var map = new MapWalls(new MapCatalogCollision(context.Content.Maps), position.Map);
        IWallGrid walls = world.Has<EventViews>(context.Target)
            ? new EventWalls().Set(map, context.Content, views)
            : map;
        if (world.Has<NpcState>(context.Target))
        {
            walls = new GroundOnlyWalls<IWallGrid>(walls);
        }

        var moved = false;
        for (var tiles = 0; tiles < effect.Tiles; tiles++)
        {
            var at = world.Read<Position>(context.Target);
            var to = WalkStep.Carry(walls, at, heading, WorldUnits.PerTile, cornerNudge: 0);
            if (to.World == at.World)
            {
                break;
            }

            using (var write = world.Write<Position>(context.Target))
            {
                write.Value = to;
            }

            SpatialIndexSync.Reconcile(world, context.Spatial, context.Target, at, to);
            moved = true;
            if (
                to.Tile != at.Tile
                && world.Has<PlayerProfile>(context.Target)
                && WarpTiles.TryFollow(
                    world,
                    context.Content,
                    context.Tick,
                    context.Spatial,
                    context.Events,
                    context.Variables,
                    context.Parties,
                    DeterministicRandom.Create(context.RandomSeed),
                    context.Target,
                    to,
                    context.Day
                )
            )
            {
                break;
            }
        }

        return moved;
    }
}

/// <summary>Queues a summon request at the effect source's place.</summary>
internal sealed class SummonEffectHandler : IEffectHandler<SummonEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, SummonEffect effect)
    {
        var world = context.World;
        if (
            context.Commands is null
            || effect.Summon.IsEmpty
            || !context.Content.Definitions.Summons.TryGet(effect.Summon, out _)
            || context.Source.IsNone
            || !world.Entities.IsAlive(context.Source)
            || !world.Has<Position>(context.Source)
        )
        {
            return false;
        }

        var position = world.Read<Position>(context.Source);
        context.Commands.Add(
            new SummonRequest(
                effect.Summon,
                context.Source,
                position.Map,
                position.World,
                position.Facing,
                position.Floor
            )
        );
        return true;
    }
}
