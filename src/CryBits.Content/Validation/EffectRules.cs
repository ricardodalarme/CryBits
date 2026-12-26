using CryBits.Content.Definitions;

namespace CryBits.Content.Validation;

/// <summary>
/// Effect rules: discriminator registration, positive limits, valid vitals, status names, and the
/// references an item effect names.
/// </summary>
/// <remarks>
/// Every diagnostic names the item and the exact effect path (<c>effects[i].field</c>) so a maker can
/// find the field in the authored JSON. Reference existence and bounds are checked here because an
/// effect is a cross-catalog citation like a quest reward, not only a scalar value.
/// </remarks>
internal static class EffectRules
{
    /// <summary>Runs the effect rules over every item definition.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        foreach (var definition in context.Definitions.Items.All)
        {
            var source = ValidationSources.Definition("item", definition.Id.Value);
            if (definition.Effects.Length > EffectLimits.MaxEffectsPerItem)
            {
                context.Error(
                    ValidationCodes.InvalidEffect,
                    FormattableString.Invariant(
                        $"The item has {definition.Effects.Length} effects, above the {EffectLimits.MaxEffectsPerItem}-effect per-item limit; the whole list would not apply atomically."),
                    source);
            }

            ConditionRules.Validate(context, definition.UseConditions, source, "useConditions");
            for (var index = 0; index < definition.Effects.Length; index++)
            {
                ValidateEffect(context, definition.Effects[index], source, FormattableString.Invariant($"effects[{index}]"));
            }
        }

        foreach (var definition in context.Definitions.Classes.All)
        {
            ValidateLevelRewards(context, definition);
        }

        foreach (var definition in context.Definitions.Get<DialogueDefinition>().All)
        {
            ValidateDialogue(context, definition);
        }

        foreach (var shop in context.Definitions.Shops.All)
        {
            var source = ValidationSources.Definition("shop", shop.Id.Value);
            ConditionRules.Validate(context, shop.EntryConditions, source, "entryConditions");
            ConditionRules.Validate(context, shop.BuyConditions, source, "buyConditions");
        }

        foreach (var quest in context.Definitions.Get<QuestDefinition>().All)
        {
            var source = ValidationSources.Definition("quest", quest.Id.Value);
            ConditionRules.Validate(context, quest.StartConditions, source, "startConditions");
            ConditionRules.Validate(context, quest.CompleteConditions, source, "completeConditions");
        }

        foreach (var map in context.Maps.All)
        {
            var source = ValidationSources.Map(map.Definition.Id);
            var warps = map.Definition.Warps;
            for (var i = 0; i < warps.Length; i++)
            {
                ConditionRules.Validate(context, warps[i].Conditions, source, FormattableString.Invariant($"warps[{i}].conditions"));
            }

            var areas = map.Definition.Areas;
            for (var i = 0; i < areas.Length; i++)
            {
                ConditionRules.Validate(context, areas[i].Conditions, source, FormattableString.Invariant($"areas[{i}].conditions"));
            }
        }

        ValidateVariables(context);
        ValidateStatuses(context);
        ValidateSpells(context);
    }

    private static void ValidateSpells(ValidationContext context)
    {
        foreach (var npc in context.Definitions.Npcs.All)
        {
            foreach (var id in npc.Spells)
            {
                if (!context.Definitions.Spells.TryGet(id, out _))
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant($"A monster casts the spell '{id.Value:D}', which does not exist."),
                        ValidationSources.Definition("npc", npc.Id.Value));
                }
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spell in context.Definitions.Spells.All)
        {
            var source = ValidationSources.Definition("spell", spell.Id.Value);
            void Refuse(string message) =>
                context.Error(ValidationCodes.InvalidLimit, FormattableString.Invariant($"Spell '{spell.Key}' {message}"), source);

            if (!seen.Add(spell.Key))
            {
                context.Error(
                    ValidationCodes.DuplicateId,
                    FormattableString.Invariant($"Another spell already uses the key '{spell.Key}'. Choose a unique key."),
                    source);
            }

            if (spell.RangeTiles is < 0 or > SpellDefinition.MaxTiles || spell.RadiusTiles is < 0 or > SpellDefinition.MaxTiles)
            {
                Refuse(FormattableString.Invariant($"range and radius must be 0 to {SpellDefinition.MaxTiles} tiles."));
            }

            if (spell.ManaCost < 0 || spell.HealthCost < 0 || spell.CostItemCount < 0 || spell.CastTicks < 0
                || spell.CooldownTicks < 0 || spell.MaxTargets < 0 || spell.LearnAtLevel < 0
                || spell.ProjectileSpeed < 0 || spell.ProjectilePierce < 0)
            {
                Refuse("has a number below zero.");
            }

            if (spell.ProjectileSpeed > 0 && spell.Target is not (SpellTarget.Enemy or SpellTarget.Direction))
            {
                Refuse("can throw a projectile only at an enemy or in a direction.");
            }

            if (spell.ProjectileHoming && (spell.Target != SpellTarget.Enemy || spell.ProjectileSpeed == 0))
            {
                Refuse("can follow a target only as a projectile aimed at an enemy.");
            }

            if (spell.CostItem is { } item)
            {
                ValidateItemReference(context, item, source, "cost");
                if (spell.CostItemCount == 0)
                {
                    Refuse("names a cost item, so costItemCount must be above zero.");
                }
            }

            foreach (var classId in spell.Classes)
            {
                if (!context.Definitions.Classes.TryGet(classId, out _))
                {
                    Refuse(FormattableString.Invariant($"names the class '{classId.Value:D}', which does not exist."));
                }
            }

            ValidateEffectList(context, spell.Effects, source, "effects");
            ValidateEffectList(context, spell.CasterEffects, source, "casterEffects");
            ConditionRules.Validate(context, spell.Conditions, source, "conditions");
        }
    }

    private static void ValidateStatuses(ValidationContext context)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var status in context.Definitions.Statuses.All)
        {
            var source = ValidationSources.Definition("status", status.Id.Value);
            if (!seen.Add(status.Key))
            {
                context.Error(
                    ValidationCodes.DuplicateId,
                    FormattableString.Invariant(
                        $"Another status already uses the key '{status.Key}'. Choose a unique key."),
                    source);
            }

            if (status.DurationTicks < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant($"Status '{status.Key}' durationTicks must be 0 or greater."),
                    source);
            }

            if (status.MaxStacks is < 1 or > StatusDefinition.MaxAllowedStacks)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"Status '{status.Key}' maxStacks must be between 1 and {StatusDefinition.MaxAllowedStacks}."),
                    source);
            }

            if (status.MaxDurationTicks < 0)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant($"Status '{status.Key}' maxDurationTicks must be 0 or greater."),
                    source);
            }

            if (status.ShieldAmount < 0 || status.PeriodicIntervalTicks < 0
                || status.PeriodicDamage < 0 || status.PeriodicHeal < 0
                || status.LightRadiusTiles is < 0 or > 16
                || status.ResistPerPointPerMille is < 0 or > 750)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant($"Status '{status.Key}' has an out-of-range numeric field."),
                    source);
            }

            if (status.PeriodicDamageType is { } periodicType
                && !context.Definitions.DamageTypes.TryGet(periodicType, out _))
            {
                context.Error(
                    ValidationCodes.InvalidEffect,
                    FormattableString.Invariant(
                        $"Status '{status.Key}' periodicDamageType names a damage type that does not exist."),
                    source);
            }

            ValidateEffectList(context, status.OnStartEffects, source, "onStartEffects");
            ValidateEffectList(context, status.OnEndEffects, source, "onEndEffects");
            ValidateEffectList(context, status.OnMaxStackEffects, source, "onMaxStackEffects");
            ValidateEffectList(context, status.OnHitEffects, source, "onHitEffects");
            ValidateEffectList(context, status.WhenHitEffects, source, "whenHitEffects");
        }
    }

    private static void ValidateEffectList(
        ValidationContext context,
        System.Collections.Immutable.ImmutableArray<Effect> effects,
        string source,
        string field)
    {
        if (effects.IsDefaultOrEmpty)
        {
            return;
        }

        for (var i = 0; i < effects.Length; i++)
        {
            ValidateEffect(context, effects[i], source, FormattableString.Invariant($"{field}[{i}]"));
        }
    }

    private static void ValidateVariables(ValidationContext context)
    {
        var seen = new HashSet<(VariableScope, string)>();
        foreach (var variable in context.Definitions.Variables.All)
        {
            var source = ValidationSources.Definition("variable", variable.Id.Value);
            if (!seen.Add((variable.Scope, variable.Key)))
            {
                context.Error(
                    ValidationCodes.DuplicateId,
                    FormattableString.Invariant(
                        $"Another {variable.Scope} variable already uses the key '{variable.Key}'. Choose a unique key."),
                    source);
            }

            if (variable.MinValue.HasValue && variable.MaxValue.HasValue && variable.MinValue.Value > variable.MaxValue.Value)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"Variable '{variable.Key}' has minValue ({variable.MinValue.Value}) greater than maxValue ({variable.MaxValue.Value})."),
                    source);
            }

            if (variable.DefaultText.Length > VariableDefinition.MaxTextLength)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"Variable '{variable.Key}' default text exceeds {VariableDefinition.MaxTextLength} characters."),
                    source);
            }
        }
    }

    private static void ValidateDialogue(ValidationContext context, DialogueDefinition definition)
    {
        var source = ValidationSources.Definition("dialogue", definition.Id.Value);
        for (var node = 0; node < definition.Nodes.Length; node++)
        {
            var path = FormattableString.Invariant($"nodes[{node}]");
            ConditionRules.Validate(context, definition.Nodes[node].Conditions, source, path + ".conditions");
            var choices = definition.Nodes[node].Choices;
            for (var choice = 0; choice < choices.Length; choice++)
            {
                var at = FormattableString.Invariant($"{path}.choices[{choice}]");
                ConditionRules.Validate(context, choices[choice].Conditions, source, at + ".conditions");
                for (var index = 0; index < choices[choice].Effects.Length; index++)
                {
                    ValidateEffect(
                        context,
                        choices[choice].Effects[index],
                        source,
                        FormattableString.Invariant($"{at}.effects[{index}]"));
                }
            }
        }
    }

    private static void ValidateLevelRewards(ValidationContext context, ClassDefinition definition)
    {
        var source = ValidationSources.Definition("class", definition.Id.Value);
        for (var reward = 0; reward < definition.LevelRewards.Length; reward++)
        {
            var effects = definition.LevelRewards[reward].Effects;
            for (var index = 0; index < effects.Length; index++)
            {
                var effect = effects[index];
                var field = FormattableString.Invariant($"levelRewards[{reward}].effects[{index}]");
                ValidateEffect(context, effect, source, field);

                if (effect is TakeItemEffect or DamageEffect or DrainEffect or ChangeVitalEffect or ChangeClassEffect
                    or ResetStatsEffect or GiveExperienceEffect or ReviveEffect)
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant(
                            $"The field '{field}' uses '{effect.Type}', which is not a reward. Use items, stat points, variables, statuses, healing or a warp."),
                        source);
                }
                else if (effect is GiveItemEffect
                    && (effect.ChancePercent != 100 || !effect.Conditions.IsDefaultOrEmpty || effect.DelayTicks != 0
                        || effect.RepeatCount != 0 || effect.Target != EffectTarget.Target
                        || !string.IsNullOrWhiteSpace(effect.AmountFormula)))
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant(
                            $"The item reward '{field}' must be plain: no chance, conditions, delay, formula or other target."),
                        source);
                }
            }
        }
    }

    internal static void ValidateEffect(
        ValidationContext context,
        Effect effect,
        string source,
        string field)
    {
        ConditionRules.Validate(context, effect.Conditions, source, field + ".conditions");
        if (!context.Effects.TryGetName(effect.GetType(), out var typeName))
        {
            context.Error(
                ValidationCodes.UnknownEffect,
                FormattableString.Invariant(
                    $"The field '{field}' holds the unknown effect type '{effect.Type}'. Register it or use a built-in effect."),
                source);
            return;
        }

        if (!string.IsNullOrWhiteSpace(effect.AmountFormula)
            && Formulas.Formula.TryParse(effect.AmountFormula, out var parsed, out _))
        {
            foreach (var name in Formulas.FormulaNames.Unknown(parsed!))
            {
                context.Error(
                    ValidationCodes.InvalidEffect,
                    FormattableString.Invariant(
                        $"The field '{field}.amountFormula' reads '{name}', which nothing provides. Check the spelling."),
                    source);
            }
        }

        if (!string.IsNullOrWhiteSpace(effect.AmountFormula)
            && !Formulas.Formula.TryParse(effect.AmountFormula, out _, out var formulaError))
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant(
                    $"The field '{field}.amountFormula' is invalid: {formulaError?.Message}"),
                source);
        }

        if (effect.ChancePercent is < 0 or > 100)
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant(
                    $"The field '{field}.chancePercent' must be between 0 and 100."),
                source);
        }

        if (effect.DelayTicks < 0 || effect.DelayTicks > EffectLimits.MaxDelayTicks)
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant(
                    $"The field '{field}.delayTicks' must be between 0 and {EffectLimits.MaxDelayTicks}."),
                source);
        }

        if (effect.RepeatCount < 0 || effect.RepeatCount > EffectLimits.MaxRepeatCount)
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant(
                    $"The field '{field}.repeatCount' must be between 0 and {EffectLimits.MaxRepeatCount}."),
                source);
        }

        if (effect.RepeatCount > 0
            && (effect.RepeatIntervalTicks < 1 || effect.RepeatIntervalTicks > EffectLimits.MaxRepeatIntervalTicks))
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant(
                    $"The field '{field}.repeatIntervalTicks' must be between 1 and {EffectLimits.MaxRepeatIntervalTicks} when repeatCount > 0."),
                source);
        }
        else if (effect.RepeatIntervalTicks < 0 || effect.RepeatIntervalTicks > EffectLimits.MaxRepeatIntervalTicks)
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant(
                    $"The field '{field}.repeatIntervalTicks' must be between 0 and {EffectLimits.MaxRepeatIntervalTicks}."),
                source);
        }

        if (effect is DamageEffect { DamageType: { } damageType }
            && !context.Definitions.DamageTypes.TryGet(damageType, out _))
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant($"The field '{field}.damageType' names a damage type that does not exist."),
                source);
        }

        if (effect.AreaRadiusTiles < 0)
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant($"The field '{field}.areaRadiusTiles' must not be negative."),
                source);
        }

        var hasFormula = !string.IsNullOrWhiteSpace(effect.AmountFormula);
        switch (effect)
        {
            case DamageEffect damage when !hasFormula:
                Positive(context, damage.Amount, source, $"{field}.amount", typeName);
                break;

            case HealEffect heal when !hasFormula:
                Positive(context, heal.Amount, source, $"{field}.amount", typeName);
                break;

            case ChangeVitalEffect change:
                if (!Enum.IsDefined(change.Vital))
                {
                    context.Error(
                        ValidationCodes.UndefinedEnum,
                        FormattableString.Invariant(
                            $"The field '{field}.vital' value '{change.Vital}' is not defined by its enum."),
                        source);
                }

                if (!hasFormula && change.Amount == 0)
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant(
                            $"The 'change_vital' effect at '{field}.amount' must not be zero."),
                        source);
                }

                break;

            case GiveItemEffect give:
                ValidateItemReference(context, give.Item, source, field);
                Positive(context, give.Amount, source, $"{field}.amount", typeName);
                break;

            case TakeItemEffect take:
                ValidateItemReference(context, take.Item, source, field);
                Positive(context, take.Amount, source, $"{field}.amount", typeName);
                break;

            case GiveExperienceEffect experience:
                Positive(context, experience.Amount, source, $"{field}.amount", typeName);
                break;

            case WarpEffect warp:
                ValidateMapPosition(context, warp.Map, warp.Position, source, field);
                if (context.TryGetMap(warp.Map, out var warped)
                    && warped.Definition.Contains(warp.Position)
                    && SpatialRules.IsBlocked(warped, warp.Position))
                {
                    context.Error(
                        ValidationCodes.BlockedTile,
                        FormattableString.Invariant(
                            $"The field '{field}.position' ({warp.Position.X}, {warp.Position.Y}) is a tile nobody can stand on."),
                        source);
                }

                break;

            case SetRespawnEffect respawn:
                ValidateMapPosition(context, respawn.Map, respawn.Position, source, field);
                if (context.TryGetMap(respawn.Map, out var respawnMap) && !respawnMap.Definition.Copy.IsShared)
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant(
                            $"The field '{field}.map' names a private or party-copy map, which cannot be a respawn place."),
                        source);
                }

                break;

            case ApplyStatusEffect apply:
                ValidateStatusName(context, apply.Status, source, $"{field}.status");
                Positive(context, apply.DurationTicks, source, $"{field}.durationTicks", typeName);
                break;

            case RemoveStatusEffect remove:
                if (string.IsNullOrWhiteSpace(remove.Status) && remove.Category == StatusCategory.None)
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant(
                            $"The field '{field}.status' must specify a status name or a status category."),
                        source);
                }

                break;

            case LearnSpellEffect learn:
                if (!context.Definitions.Spells.Items.Any(spell => spell.Key == learn.Spell))
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant($"The field '{field}.spell' names the spell '{learn.Spell}', which does not exist."),
                        source);
                }

                break;

            case DashEffect dash:
                Positive(context, dash.Tiles, source, $"{field}.tiles", typeName);
                break;

            case SetVariableEffect setVar:
                if (!VariableDefinition.IsValidKey(setVar.Key))
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant($"The field '{field}.key' is not a valid variable key."),
                        source);
                }

                break;

            case ReviveEffect { HpPercent: < 1 or > 100 }:
                context.Error(
                    ValidationCodes.InvalidEffect,
                    FormattableString.Invariant($"The field '{field}.hpPercent' must be 1 to 100."),
                    source);
                break;

            case DrainEffect drain:
                if (drain.HealPercent is < 0 or > 200)
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant($"The field '{field}.healPercent' must be 0 to 200."),
                        source);
                }

                if (!hasFormula)
                {
                    Positive(context, drain.Amount, source, $"{field}.amount", typeName);
                }

                break;

            case GiveStatPointsEffect statPoints:
                Positive(context, statPoints.Amount, source, $"{field}.amount", typeName);
                break;

            case PlayVisualEffect visual:
                if (context.Definitions.Knows(typeof(VisualEffectDefinition), visual.Visual.Value) == false
                    || visual.Visual.IsEmpty)
                {
                    context.Error(
                        ValidationCodes.MissingAsset,
                        FormattableString.Invariant(
                            $"The field '{field}.visual' references a visual effect that does not exist."),
                        source);
                }

                break;

            case ChangeClassEffect changeClass:
                if (!context.TryGetClass(changeClass.ClassId, out _))
                {
                    context.Error(
                        ValidationCodes.MissingClass,
                        FormattableString.Invariant(
                            $"The field '{field}.class' references a class that does not exist in the class catalog."),
                        source);
                }

                break;
        }
    }

    private static void ValidateItemReference(
        ValidationContext context,
        CryBits.Core.Ids.ContentId<ItemDefinition> item,
        string source,
        string field)
    {
        if (!context.TryGetItem(item, out _))
        {
            context.Error(
                ValidationCodes.MissingItem,
                FormattableString.Invariant(
                    $"The field '{field}.item' references the item '{item.Value:D}', which does not exist in the item catalog."),
                source);
        }
    }

    private static void ValidateMapPosition(
        ValidationContext context,
        CryBits.Core.Ids.MapId mapId,
        CryBits.Core.Math.TilePosition position,
        string source,
        string field)
    {
        if (!context.TryGetMap(mapId, out var map))
        {
            context.Error(
                ValidationCodes.MissingMap,
                FormattableString.Invariant(
                    $"The field '{field}.map' references the map '{mapId.Value:D}', which does not exist in the map catalog."),
                source);
            return;
        }

        if (!map.Definition.Contains(position))
        {
            context.Error(
                ValidationCodes.OutOfBounds,
                FormattableString.Invariant(
                    $"The field '{field}.position' ({position.X}, {position.Y}) is outside the bounds of map '{mapId.Value:D}'."),
                source);
        }
    }

    private static void ValidateStatusName(
        ValidationContext context,
        string? status,
        string source,
        string field)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant($"The field '{field}' must be a non-empty status name."),
                source);
        }
    }

    private static void Positive(
        ValidationContext context,
        long value,
        string source,
        string field,
        string typeName)
    {
        if (value <= 0)
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant(
                    $"The '{typeName}' effect field '{field}' must be above zero, but it is {value}."),
                source);
        }
    }
}
