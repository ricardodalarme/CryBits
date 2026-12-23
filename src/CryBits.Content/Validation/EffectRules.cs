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

            for (var index = 0; index < definition.Effects.Length; index++)
            {
                ValidateEffect(context, definition.Effects[index], source, index);
            }
        }
    }

    private static void ValidateEffect(
        ValidationContext context,
        Effect effect,
        string source,
        int index)
    {
        if (!context.Effects.TryGetName(effect.GetType(), out var typeName))
        {
            context.Error(
                ValidationCodes.UnknownEffect,
                FormattableString.Invariant(
                    $"The field 'effects[{index}]' holds the unknown effect type '{effect.Type}'. Register it or use a built-in effect."),
                source);
            return;
        }

        if (!string.IsNullOrWhiteSpace(effect.AmountFormula)
            && !Formulas.Formula.TryParse(effect.AmountFormula, out _, out var formulaError))
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant(
                    $"The field 'effects[{index}].amountFormula' is invalid: {formulaError?.Message}"),
                source);
        }

        if (effect.ChancePercent is < 0 or > 100)
        {
            context.Error(
                ValidationCodes.InvalidEffect,
                FormattableString.Invariant(
                    $"The field 'effects[{index}].chancePercent' must be between 0 and 100."),
                source);
        }

        var hasFormula = !string.IsNullOrWhiteSpace(effect.AmountFormula);
        switch (effect)
        {
            case DamageEffect damage when !hasFormula:
                Positive(context, damage.Amount, source, $"effects[{index}].amount", typeName);
                break;

            case HealEffect heal when !hasFormula:
                Positive(context, heal.Amount, source, $"effects[{index}].amount", typeName);
                break;

            case ChangeVitalEffect change:
                if (!Enum.IsDefined(change.Vital))
                {
                    context.Error(
                        ValidationCodes.UndefinedEnum,
                        FormattableString.Invariant(
                            $"The field 'effects[{index}].vital' value '{change.Vital}' is not defined by its enum."),
                        source);
                }

                if (!hasFormula && change.Amount == 0)
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant(
                            $"The 'change_vital' effect at 'effects[{index}].amount' must not be zero."),
                        source);
                }

                break;

            case GiveItemEffect give:
                ValidateItemReference(context, give.Item, source, index);
                Positive(context, give.Amount, source, $"effects[{index}].amount", typeName);
                break;

            case TakeItemEffect take:
                ValidateItemReference(context, take.Item, source, index);
                Positive(context, take.Amount, source, $"effects[{index}].amount", typeName);
                break;

            case GiveExperienceEffect experience:
                Positive(context, experience.Amount, source, $"effects[{index}].amount", typeName);
                break;

            case WarpEffect warp:
                ValidateWarp(context, warp, source, index);
                break;

            case ApplyStatusEffect apply:
                ValidateStatusName(context, apply.Status, source, $"effects[{index}].status");
                Positive(context, apply.DurationTicks, source, $"effects[{index}].durationTicks", typeName);
                break;

            case RemoveStatusEffect remove:
                ValidateStatusName(context, remove.Status, source, $"effects[{index}].status");
                break;

            case SetVariableEffect setVar:
                if (!VariableDefinition.IsValidKey(setVar.Key))
                {
                    context.Error(
                        ValidationCodes.InvalidEffect,
                        FormattableString.Invariant($"The field 'effects[{index}].key' is not a valid variable key."),
                        source);
                }

                break;

            case DrainEffect drain:
                if (!hasFormula)
                {
                    Positive(context, drain.Amount, source, $"effects[{index}].amount", typeName);
                }

                break;

            case GiveStatPointsEffect statPoints:
                Positive(context, statPoints.Amount, source, $"effects[{index}].amount", typeName);
                break;
        }
    }

    private static void ValidateItemReference(
        ValidationContext context,
        CryBits.Core.Ids.ContentId<ItemDefinition> item,
        string source,
        int index)
    {
        if (!context.TryGetItem(item, out _))
        {
            context.Error(
                ValidationCodes.MissingItem,
                FormattableString.Invariant(
                    $"The field 'effects[{index}].item' references the item '{item.Value:D}', which does not exist in the item catalog."),
                source);
        }
    }

    private static void ValidateWarp(
        ValidationContext context,
        WarpEffect warp,
        string source,
        int index)
    {
        if (!context.TryGetMap(warp.Map, out var map))
        {
            context.Error(
                ValidationCodes.MissingMap,
                FormattableString.Invariant(
                    $"The field 'effects[{index}].map' references the map '{warp.Map.Value:D}', which does not exist in the map catalog."),
                source);
            return;
        }

        if (!map.Definition.Contains(warp.Position))
        {
            context.Error(
                ValidationCodes.OutOfBounds,
                FormattableString.Invariant(
                    $"The field 'effects[{index}].position' ({warp.Position.X}, {warp.Position.Y}) is outside the bounds of map '{warp.Map.Value:D}'."),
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
