using CryBits.Content.Definitions.Items;
using CryBits.Content.Rules;
using CryBits.Core.Ids;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for loot table definitions.</summary>
internal static class LootValidationRules
{
    internal static void ValidateLootTable(ValidationContext context, LootTableDefinition table)
    {
        var source = ValidationSources.Definition("loot table", table.Id.Value);
        GameTuningValidationRules.Check(
            context,
            table.Rolls is >= 0 and <= LootTableDefinition.MaxRolls,
            source,
            "the picks must be 0 to 20"
        );
        GameTuningValidationRules.Check(
            context,
            table.Entries.Length <= LootTableDefinition.MaxEntries,
            source,
            "a loot table holds at most 100 entries"
        );

        for (var index = 0; index < table.Entries.Length; index++)
        {
            var entry = table.Entries[index];
            ConditionRules.Validate(
                context,
                entry.Conditions,
                source,
                FormattableString.Invariant($"entries[{index}].conditions")
            );
            if (entry.ChancePerMille is < 0 or > 1000)
            {
                context.Error(
                    ValidationCodes.InvalidLootChance,
                    FormattableString.Invariant(
                        $"The loot chance must be between 0 and 1000 per mille, but it is {entry.ChancePerMille}."
                    ),
                    source
                );
            }

            if (entry.MinAmount <= 0 || entry.MinAmount > entry.MaxAmount)
            {
                context.Error(
                    ValidationCodes.InvalidLootRange,
                    FormattableString.Invariant(
                        $"The loot amount range {entry.MinAmount}..{entry.MaxAmount} must be positive and non-empty."
                    ),
                    source
                );
            }

            GameTuningValidationRules.Check(context, entry.Weight >= 0, source, "a loot weight must not be negative");
            GameTuningValidationRules.Check(
                context,
                entry.Item is null || entry.Table is null,
                source,
                "a loot entry gives an item or a table, not both"
            );
            if (entry.Weight == 0 && entry.ChancePerMille == 0)
            {
                context.Warning(
                    ValidationCodes.InvalidLootChance,
                    "A loot entry without a weight has a chance of zero, so it can never drop.",
                    source
                );
            }
        }

        var worst = WorstUse(context, table, []);
        if (worst.Loops)
        {
            context.Error(ValidationCodes.InvalidLootRange, "A loot table contains itself.", source);
        }
        else if (worst.Height > LootTableDefinition.MaxDepth)
        {
            context.Error(
                ValidationCodes.InvalidLootRange,
                FormattableString.Invariant($"Loot tables are nested more than {LootTableDefinition.MaxDepth} deep."),
                source
            );
        }
        else if (worst.Stacks > LootRoller.MaxStacks || worst.Steps > LootRoller.MaxSteps)
        {
            context.Error(
                ValidationCodes.InvalidLootRange,
                FormattableString.Invariant(
                    $"One use can make {worst.Steps} picks and give {worst.Stacks} stacks; the limits are {LootRoller.MaxSteps} and {LootRoller.MaxStacks}."
                ),
                source
            );
        }
    }

    // The most one use of a table can do, counted the way the roller spends its budget.
    internal static LootUse WorstUse(
        ValidationContext context,
        LootTableDefinition table,
        Dictionary<ContentId<LootTableDefinition>, LootUse> known
    )
    {
        if (known.TryGetValue(table.Id, out var done))
        {
            return done;
        }

        // Reaching a table that is still being counted means it contains itself.
        known[table.Id] = new LootUse(0, 0, 0, Loops: true);

        long stacks = 0;
        long steps = 1;
        var height = 1;
        var loops = false;
        var weighted = new List<LootUse>();
        foreach (var entry in table.Entries)
        {
            var use = new LootUse(entry.Item is null ? 0 : 1, 0, 0, Loops: false);
            if (entry.Table is { } nested && context.Definitions.LootTables.TryGet(nested, out var inner))
            {
                use = WorstUse(context, inner, known);
                height = Math.Max(height, use.Height + 1);
                loops |= use.Loops;
            }

            if (entry.Weight > 0)
            {
                weighted.Add(use);
                continue;
            }

            stacks = Cap(stacks + use.Stacks);
            steps = Cap(steps + 1 + use.Steps);
        }

        var rolls = Math.Clamp(table.Rolls, 0, LootTableDefinition.MaxRolls);
        if (weighted.Count > 0)
        {
            stacks = Cap(
                stacks
                    + (
                        table.NoRepeats
                            ? weighted.Select(static use => use.Stacks).OrderDescending().Take(rolls).Sum()
                            : rolls * weighted.Max(static use => use.Stacks)
                    )
            );
            var picks = table.NoRepeats ? Math.Min(rolls, weighted.Count) : rolls;
            steps = Cap(
                steps
                    + (
                        table.NoRepeats
                            ? picks + weighted.Select(static use => use.Steps).OrderDescending().Take(picks).Sum()
                            : picks * (1 + weighted.Max(static use => use.Steps))
                    )
            );
        }

        return known[table.Id] = new LootUse(stacks, steps, height, loops);
    }

    internal static long Cap(long value) => Math.Min(value, 1_000_000_000);

    internal readonly record struct LootUse(long Stacks, long Steps, int Height, bool Loops);
}
