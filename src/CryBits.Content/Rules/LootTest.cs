using CryBits.Content.Definitions.Items;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;

namespace CryBits.Content.Rules;

/// <summary>What one item yields over many test rolls.</summary>
/// <param name="Item">The item.</param>
/// <param name="Uses">The rolls that dropped it at least once.</param>
/// <param name="Amount">The total amount dropped.</param>
public readonly record struct LootTally(ContentId<ItemDefinition> Item, int Uses, long Amount);

/// <summary>Rolls a loot source many times so a maker sees what players will really get.</summary>
public static class LootTest
{
    /// <summary>Runs <paramref name="roll"/> repeatedly with a fixed seed and counts the drops.</summary>
    /// <param name="times">How many rolls.</param>
    /// <param name="seed">The fixed seed.</param>
    /// <param name="roll">One roll of the source.</param>
    /// <returns>One tally per item, the most frequent first.</returns>
    public static IReadOnlyList<LootTally> Run(int times, ulong seed, LootSource roll)
    {
        ArgumentNullException.ThrowIfNull(roll);
        var random = DeterministicRandom.Create(seed);
        var totals = new Dictionary<ContentId<ItemDefinition>, (int Uses, long Amount, int Last)>();
        var results = new List<LootResult>();
        for (var use = 1; use <= times; use++)
        {
            results.Clear();
            roll(ref random, results);
            foreach (var result in results)
            {
                _ = totals.TryGetValue(result.Item, out var total);
                totals[result.Item] = (total.Uses + (total.Last == use ? 0 : 1), total.Amount + result.Amount, use);
            }
        }

        return
        [
            .. totals
                .Select(static pair => new LootTally(pair.Key, pair.Value.Uses, pair.Value.Amount))
                .OrderByDescending(static tally => tally.Uses)
                .ThenBy(static tally => tally.Item.Value),
        ];
    }
}

/// <summary>One roll of a loot source.</summary>
/// <param name="random">The seeded generator.</param>
/// <param name="results">Receives the dropped stacks.</param>
public delegate void LootSource(ref DeterministicRandom random, ICollection<LootResult> results);
