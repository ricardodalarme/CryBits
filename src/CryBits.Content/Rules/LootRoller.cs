using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;

namespace CryBits.Content.Rules;

/// <summary>One stack a loot roll produced.</summary>
/// <param name="Item">The dropped item.</param>
/// <param name="Amount">The stack size.</param>
public readonly record struct LootResult(ContentId<ItemDefinition> Item, int Amount);

/// <summary>
/// Rolls loot tables. The server and the editor's test roll share it, so the numbers a maker sees are the
/// numbers players get.
/// </summary>
public static class LootRoller
{
    /// <summary>The most stacks one use can give, whatever the tables say.</summary>
    public const int MaxStacks = 50;

    /// <summary>The most tables visited and entries picked by one use.</summary>
    public const int MaxSteps = 500;

    private const int PerMille = 1000;

    /// <summary>Rolls one table and appends what drops.</summary>
    /// <param name="table">The table.</param>
    /// <param name="tables">The catalog that resolves tables inside tables.</param>
    /// <param name="random">The seeded generator, advanced by the roll.</param>
    /// <param name="chanceMultiplierPerMille">The game's drop multiplier; 1000 is neutral and zero drops nothing.</param>
    /// <param name="holds">Checks an entry's conditions, or <see langword="null"/> to treat every one as met.</param>
    /// <param name="results">Receives the dropped stacks.</param>
    public static void Roll(
        LootTableDefinition table,
        DefinitionCatalog<LootTableDefinition> tables,
        ref DeterministicRandom random,
        int chanceMultiplierPerMille,
        Func<ImmutableArray<Condition>, bool>? holds,
        ICollection<LootResult> results
    )
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(results);

        if (chanceMultiplierPerMille > 0)
        {
            var budget = new Budget();
            Roll(table, tables, ref random, chanceMultiplierPerMille, holds, results, budget, depth: 0);
        }
    }

    /// <summary>Rolls everything one NPC drops: its own entries first, then its shared tables.</summary>
    /// <param name="npc">The defeated NPC.</param>
    /// <param name="tables">The loot table catalog.</param>
    /// <param name="random">The seeded generator, advanced by the roll.</param>
    /// <param name="chanceMultiplierPerMille">The game's drop multiplier.</param>
    /// <param name="holds">Checks an entry's conditions, or <see langword="null"/> to treat every one as met.</param>
    /// <param name="results">Receives the dropped stacks.</param>
    public static void Roll(
        NpcDefinition npc,
        DefinitionCatalog<LootTableDefinition> tables,
        ref DeterministicRandom random,
        int chanceMultiplierPerMille,
        Func<ImmutableArray<Condition>, bool>? holds,
        ICollection<LootResult> results
    )
    {
        ArgumentNullException.ThrowIfNull(npc);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(results);

        var budget = new Budget();
        foreach (var drop in npc.Drops)
        {
            var chance = (int)Math.Min((long)drop.ChancePerMille * chanceMultiplierPerMille / PerMille, PerMille);
            if (chance > 0 && random.NextBool(chance, PerMille) && budget.TakeStack())
            {
                var minimum = Math.Max(drop.MinAmount, 1);
                var maximum = Math.Max(drop.MaxAmount, minimum);
                var amount =
                    maximum == minimum ? minimum : minimum + (int)random.NextInt64(0, (long)maximum - minimum + 1);
                results.Add(new LootResult(drop.Item, amount));
            }
        }

        foreach (var id in npc.LootTables)
        {
            if (chanceMultiplierPerMille > 0 && tables.TryGet(id, out var table))
            {
                Roll(table, tables, ref random, chanceMultiplierPerMille, holds, results, budget, depth: 0);
            }
        }
    }

    private static void Roll(
        LootTableDefinition table,
        DefinitionCatalog<LootTableDefinition> tables,
        ref DeterministicRandom random,
        int multiplier,
        Func<ImmutableArray<Condition>, bool>? holds,
        ICollection<LootResult> results,
        Budget budget,
        int depth
    )
    {
        if (depth >= LootTableDefinition.MaxDepth || !budget.TakeStep())
        {
            return;
        }

        var entries = table.Entries;
        Span<bool> allowed = stackalloc bool[Math.Min(entries.Length, LootTableDefinition.MaxEntries)];
        long total = 0;
        for (var index = 0; index < allowed.Length; index++)
        {
            var entry = entries[index];
            allowed[index] = entry.Conditions.IsDefaultOrEmpty || holds is null || holds(entry.Conditions);
            if (!allowed[index])
            {
                continue;
            }

            if (entry.Weight > 0)
            {
                total += entry.Weight;
                continue;
            }

            var chance = (int)Math.Min((long)entry.ChancePerMille * multiplier / PerMille, PerMille);
            if (chance > 0 && random.NextBool(chance, PerMille) && budget.TakeStep())
            {
                Give(entry, tables, ref random, multiplier, holds, results, budget, depth);
            }
        }

        var rolls = Math.Min(table.Rolls, LootTableDefinition.MaxRolls);
        for (var roll = 0; roll < rolls && total > 0 && budget.TakeStep(); roll++)
        {
            var pick = random.NextInt64(0, total);
            for (var index = 0; index < allowed.Length; index++)
            {
                var entry = entries[index];
                if (!allowed[index] || entry.Weight <= 0)
                {
                    continue;
                }

                pick -= entry.Weight;
                if (pick >= 0)
                {
                    continue;
                }

                Give(entry, tables, ref random, multiplier, holds, results, budget, depth);
                if (table.NoRepeats)
                {
                    allowed[index] = false;
                    total -= entry.Weight;
                }

                break;
            }
        }
    }

    private static void Give(
        LootTableEntry entry,
        DefinitionCatalog<LootTableDefinition> tables,
        ref DeterministicRandom random,
        int multiplier,
        Func<ImmutableArray<Condition>, bool>? holds,
        ICollection<LootResult> results,
        Budget budget,
        int depth
    )
    {
        if (entry.Table is { } nested)
        {
            if (tables.TryGet(nested, out var table))
            {
                Roll(table, tables, ref random, multiplier, holds, results, budget, depth + 1);
            }

            return;
        }

        if (entry.Item is not { } item || !budget.TakeStack())
        {
            return;
        }

        var minimum = Math.Max(entry.MinAmount, 1);
        var maximum = Math.Max(entry.MaxAmount, minimum);
        var amount = maximum == minimum ? minimum : minimum + (int)random.NextInt64(0, (long)maximum - minimum + 1);
        results.Add(new LootResult(item, amount));
    }

    // What is left of one use; shared by every table it reaches.
    private sealed class Budget
    {
        private int _stacks = MaxStacks;
        private int _steps = MaxSteps;

        public bool TakeStack() => _stacks > 0 && _stacks-- > 0;

        public bool TakeStep() => _steps > 0 && _steps-- > 0;
    }
}
