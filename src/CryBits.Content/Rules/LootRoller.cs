using System.Collections.Immutable;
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
/// Rolls what an NPC drops. The server and the editor's test roll share it, so the numbers a maker sees are
/// the numbers players get.
/// </summary>
public static class LootRoller
{
    /// <summary>The most stacks one defeat can give.</summary>
    public const int MaxStacks = 50;

    private const int PerMille = 1000;

    /// <summary>Rolls every drop of one NPC and appends what falls.</summary>
    /// <param name="npc">The defeated NPC.</param>
    /// <param name="random">The seeded generator, advanced by the roll.</param>
    /// <param name="chanceMultiplierPerMille">The game's drop multiplier; 1000 is neutral and zero drops nothing.</param>
    /// <param name="holds">Checks a drop's conditions, or <see langword="null"/> to treat every one as met.</param>
    /// <param name="results">Receives the dropped stacks.</param>
    public static void Roll(
        NpcDefinition npc,
        ref DeterministicRandom random,
        int chanceMultiplierPerMille,
        Func<ImmutableArray<Condition>, bool>? holds,
        ICollection<LootResult> results
    )
    {
        ArgumentNullException.ThrowIfNull(npc);
        ArgumentNullException.ThrowIfNull(results);

        var stacks = 0;
        foreach (var drop in npc.Drops)
        {
            if (!Counts(drop.Conditions, holds))
            {
                continue;
            }

            var chance = (int)Math.Min((long)drop.ChancePerMille * chanceMultiplierPerMille / PerMille, PerMille);
            if (chance <= 0 || !random.NextBool(chance, PerMille))
            {
                continue;
            }

            if (drop.OneOf.IsEmpty)
            {
                Give(drop.Item, drop.MinAmount, drop.MaxAmount, ref random, results, ref stacks);
            }
            else
            {
                Pick(drop, ref random, holds, results, ref stacks);
            }
        }
    }

    private static void Pick(
        in LootEntry drop,
        ref DeterministicRandom random,
        Func<ImmutableArray<Condition>, bool>? holds,
        ICollection<LootResult> results,
        ref int stacks
    )
    {
        var choices = drop.OneOf;
        Span<int> weights = stackalloc int[Math.Min(choices.Length, LootEntry.MaxChoices)];
        long total = 0;
        for (var index = 0; index < weights.Length; index++)
        {
            weights[index] = Counts(choices[index].Conditions, holds) ? Math.Max(choices[index].Weight, 0) : 0;
            total += weights[index];
        }

        var picks = Math.Min(drop.Picks, LootEntry.MaxPicks);
        for (var pick = 0; pick < picks && total > 0; pick++)
        {
            var at = random.NextInt64(0, total);
            var index = 0;
            while (at >= weights[index])
            {
                at -= weights[index++];
            }

            var choice = choices[index];
            Give(choice.Item, choice.MinAmount, choice.MaxAmount, ref random, results, ref stacks);
            if (drop.NoRepeats)
            {
                total -= weights[index];
                weights[index] = 0;
            }
        }
    }

    private static bool Counts(ImmutableArray<Condition> conditions, Func<ImmutableArray<Condition>, bool>? holds) =>
        conditions.IsEmpty || holds is null || holds(conditions);

    private static void Give(
        ContentId<ItemDefinition>? item,
        int minAmount,
        int maxAmount,
        ref DeterministicRandom random,
        ICollection<LootResult> results,
        ref int stacks
    )
    {
        if (item is not { } dropped || stacks >= MaxStacks)
        {
            return;
        }

        var minimum = Math.Max(minAmount, 1);
        var maximum = Math.Max(maxAmount, minimum);
        var amount = maximum == minimum ? minimum : minimum + (int)random.NextInt64(0, (long)maximum - minimum + 1);
        results.Add(new LootResult(dropped, amount));
        stacks++;
    }
}
