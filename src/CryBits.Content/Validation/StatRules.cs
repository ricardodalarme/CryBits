using CryBits.Content.Definitions;

namespace CryBits.Content.Validation;

/// <summary>
/// Rules for the data-defined stats, vitals, equipment slots, item categories, damage types and rarities.
/// </summary>
internal static class StatRules
{
    /// <summary>Runs the rules for the game-defined gameplay catalogs.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        ValidateStats(context);
        ValidateVitals(context);
        ValidateEquipmentSlots(context);
        ValidateItemCategories(context);
        ValidateDamageTypes(context);
        ValidateRarities(context);
        ValidateReferences(context);
    }

    private static void ValidateStats(ValidationContext context)
    {
        var definitions = context.Definitions.Stats;
        if (definitions.Count > StatDefinition.MaxCount)
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                FormattableString.Invariant(
                    $"A game can define at most {StatDefinition.MaxCount} stats, but it defines {definitions.Count}."),
                ValidationSources.Definition("stats", Guid.Empty));
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in definitions.All)
        {
            var source = ValidationSources.Definition("stat", definition.Id.Value);
            if (!keys.Add(definition.Key))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The stat key '{definition.Key}' is used twice."),
                    source);
            }

            if (BuiltInStats.IsBuiltIn(definition.Key))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"The stat key '{definition.Key}' belongs to the engine's built-in attributes."),
                    source);
            }

            if (definition.Minimum > definition.Maximum)
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"The stat '{definition.Key}' has minimum {definition.Minimum} above its maximum {definition.Maximum}."),
                    source);
            }

            if (!definition.IsDerived
                && (definition.StartingValue < definition.Minimum || definition.StartingValue > definition.Maximum))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"The starting value {definition.StartingValue} of stat '{definition.Key}' is outside {definition.Minimum}..{definition.Maximum}."),
                    source);
            }

            if (definition.Formula is { } formula)
            {
                if (!StatFormula.TryValidate(formula, out var identifiers, out var error))
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant(
                            $"The formula '{formula}' of stat '{definition.Key}' is invalid: {error}"),
                        source);
                    continue;
                }

                foreach (var identifier in identifiers)
                {
                    if (!string.Equals(identifier, "level", StringComparison.Ordinal)
                        && !BuiltInStats.IsBuiltIn(identifier)
                        && !HasStatKey(context.Definitions, identifier))
                    {
                        context.Error(
                            ValidationCodes.InvalidDefinition,
                            FormattableString.Invariant(
                                $"The formula '{formula}' of stat '{definition.Key}' names '{identifier}', which is not a stat key."),
                            source);
                    }
                }
            }
        }
    }

    private static void ValidateVitals(ValidationContext context)
    {
        var definitions = context.Definitions.Vitals;
        if (definitions.Count > VitalDefinition.MaxCount)
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                FormattableString.Invariant(
                    $"A game can define at most {VitalDefinition.MaxCount} vitals, but it defines {definitions.Count}."),
                ValidationSources.Definition("vitals", Guid.Empty));
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in definitions.All)
        {
            var source = ValidationSources.Definition("vital", definition.Id.Value);
            if (!keys.Add(definition.Key))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The vital key '{definition.Key}' is used twice."),
                    source);
            }

            if (definition.Key is "hp" or "mp")
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The vital key '{definition.Key}' is reserved for the built-in pools."),
                    source);
            }

            if (definition.Maximum < 0 || definition.StartingAmount < 0 || definition.StartingAmount > definition.Maximum)
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"The vital '{definition.Key}' must have a non-negative maximum with a starting amount within it."),
                    source);
            }

            ValidateRegen(context, definition.Key, "combat", definition.CombatRegen, source);
            ValidateRegen(context, definition.Key, "resting", definition.RestingRegen, source);
            ValidateRegen(context, definition.Key, "moving", definition.MovingRegen, source);
            if (definition.DecayAmount < 0 || definition.DecayIntervalTicks < 0)
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The vital '{definition.Key}' has a negative decay value."),
                    source);
            }
        }
    }

    private static void ValidateRegen(
        ValidationContext context,
        string key,
        string situation,
        VitalRegenRules rules,
        string source)
    {
        if (rules.IntervalTicks < 0 || rules.PercentPerMille is < 0 or > 1000)
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                FormattableString.Invariant(
                    $"The {situation} regeneration of vital '{key}' must have a non-negative interval and a share within 0..1000 per mille."),
                source);
        }
    }

    private static void ValidateEquipmentSlots(ValidationContext context)
    {
        var definitions = context.Definitions.EquipmentSlots;
        if (EquipmentSlotCatalog.CustomSlotCount(context.Definitions) > EquipmentSlotCatalog.MaxTotalSlots - EquipmentSlotCatalog.BuiltInCapacity)
        {
            context.Error(
                ValidationCodes.InvalidDefinition,
                FormattableString.Invariant(
                    $"A game can define at most {EquipmentSlotCatalog.MaxTotalSlots - EquipmentSlotCatalog.BuiltInCapacity} equipment slots including copies."),
                ValidationSources.Definition("equipmentSlots", Guid.Empty));
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in definitions.All)
        {
            var source = ValidationSources.Definition("slot", definition.Id.Value);
            if (!keys.Add(definition.Key))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The equipment slot key '{definition.Key}' is used twice."),
                    source);
            }

            if (definition.Copies is < 1 or > 4)
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"The equipment slot '{definition.Key}' must have 1 to 4 copies, but it has {definition.Copies}."),
                    source);
            }

            if (definition.RequiredStatKey is { } requiredKey
                && !BuiltInStats.IsBuiltIn(requiredKey)
                && !HasStatKey(context.Definitions, requiredKey))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"The equipment slot '{definition.Key}' requires the stat '{requiredKey}', which is not a stat key."),
                    source);
            }

            if (definition.RequiredStatValue < 0)
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"The equipment slot '{definition.Key}' has a negative required stat value."),
                    source);
            }

            foreach (var category in definition.Categories)
            {
                if (!context.Definitions.ItemCategories.TryGet(category, out _))
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant(
                            $"The equipment slot '{definition.Key}' names an item category that does not exist."),
                        source);
                }
            }
        }
    }

    private static void ValidateItemCategories(ValidationContext context)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in context.Definitions.ItemCategories.All)
        {
            var source = ValidationSources.Definition("category", definition.Id.Value);
            if (!keys.Add(definition.Key))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The item category key '{definition.Key}' is used twice."),
                    source);
            }

            if (definition.Parent is { } parent)
            {
                if (parent == definition.Id)
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant($"The item category '{definition.Key}' cannot be its own parent."),
                        source);
                }
                else if (!context.Definitions.ItemCategories.TryGet(parent, out _))
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant(
                            $"The item category '{definition.Key}' names a parent category that does not exist."),
                        source);
                }
                else if (ItemCategoryRules.HasCycle(context.Definitions, definition.Id))
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant(
                            $"The item category '{definition.Key}' is part of a parent loop."),
                        source);
                }
            }
        }
    }

    private static void ValidateDamageTypes(ValidationContext context)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in context.Definitions.DamageTypes.All)
        {
            if (!keys.Add(definition.Key))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The damage type key '{definition.Key}' is used twice."),
                    ValidationSources.Definition("damageType", definition.Id.Value));
            }
        }
    }

    private static void ValidateRarities(ValidationContext context)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in context.Definitions.Rarities.All)
        {
            if (!keys.Add(definition.Key))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The rarity key '{definition.Key}' is used twice."),
                    ValidationSources.Definition("rarity", definition.Id.Value));
            }
        }
    }

    private static void ValidateReferences(ValidationContext context)
    {
        foreach (var definition in context.Definitions.Classes.All)
        {
            var source = ValidationSources.Definition("class", definition.Id.Value);
            ValidateResistances(context, definition.Resistances, source);
            ValidateModifiers(context, definition.StatModifiers, source);
        }

        foreach (var definition in context.Definitions.Npcs.All)
        {
            ValidateResistances(
                context,
                definition.Resistances,
                ValidationSources.Definition("npc", definition.Id.Value));
        }

        foreach (var definition in context.Definitions.Items.All)
        {
            var source = ValidationSources.Definition("item", definition.Id.Value);
            ValidateResistances(context, definition.Resistances, source);
            if (definition.EquipSlotId is { } slot)
            {
                if (!context.Definitions.EquipmentSlots.TryGet(slot, out var slotDefinition))
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant($"The item names an equipment slot that does not exist."),
                        source);
                }
                else if (slotDefinition is not null
                    && !ItemCategoryRules.Fits(context.Definitions, slotDefinition.Categories, definition.Category))
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        "The item category does not fit its equipment slot's categories.",
                        source);
                }
            }

            if (definition.Category is { } category && !context.Definitions.ItemCategories.TryGet(category, out _))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    "The item names an item category that does not exist.",
                    source);
            }

            if (definition.Rarity is { } rarity && !context.Definitions.Rarities.TryGet(rarity, out _))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    "The item names a rarity that does not exist.",
                    source);
            }

            if (definition.DamageType is { } damageType && !context.Definitions.DamageTypes.TryGet(damageType, out _))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    "The item names a damage type that does not exist.",
                    source);
            }

            foreach (var modifier in definition.StatModifiers)
            {
                if (!BuiltInStats.IsBuiltIn(modifier.StatKey)
                    && !HasStatKey(context.Definitions, modifier.StatKey))
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant(
                            $"The item names the stat '{modifier.StatKey}', which is not a stat key."),
                        source);
                }
            }
        }
    }

    private static void ValidateModifiers(
        ValidationContext context,
        System.Collections.Immutable.ImmutableArray<StatModifier> modifiers,
        string source)
    {
        foreach (var modifier in modifiers)
        {
            if (!BuiltInStats.IsBuiltIn(modifier.StatKey)
                && !HasStatKey(context.Definitions, modifier.StatKey))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"A modifier names the stat '{modifier.StatKey}', which is not a stat key."),
                    source);
            }
        }
    }

    private static bool HasStatKey(CryBits.Content.Catalogs.DefinitionSet definitions, string key)
    {
        foreach (var definition in definitions.Stats.All)
        {
            if (string.Equals(definition.Key, key, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void ValidateResistances(
        ValidationContext context,
        System.Collections.Immutable.ImmutableArray<DamageResistance> resistances,
        string source)
    {
        foreach (var resistance in resistances)
        {
            if (!context.Definitions.DamageTypes.TryGet(resistance.Type, out _))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    "A resistance names a damage type that does not exist.",
                    source);
            }

            if (!resistance.IsValid)
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"A damage resistance multiplier must be between {DamageResistance.MinPerMille} and {DamageResistance.MaxPerMille} per mille, but it is {resistance.PerMille}."),
                    source);
            }
        }
    }
}
