using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Determinism;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Summons;

namespace CryBits.Gameplay.Server.Effects;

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
