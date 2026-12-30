using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Crafting;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Spells;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Effects;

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
