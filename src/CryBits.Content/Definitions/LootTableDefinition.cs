using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.ComponentModel;

namespace CryBits.Content.Definitions;

/// <summary>
/// A reusable list of rewards that NPCs share. Entries with a weight form a pool that is picked
/// <see cref="Rolls"/> times; every other entry is rolled on its own.
/// </summary>
public sealed record LootTableDefinition : Definition<LootTableDefinition>
{
    /// <summary>The most picks one table can make.</summary>
    public const int MaxRolls = 20;

    /// <summary>The most entries one table can hold.</summary>
    public const int MaxEntries = 100;

    /// <summary>How deep tables can be placed inside tables.</summary>
    public const int MaxDepth = 8;

    private readonly ImmutableArray<LootTableEntry> _entries = [];

    /// <summary>How many times the weighted entries are picked.</summary>
    [DisplayName("Picks")]
    [Description("How many times one entry is picked from those that have a weight.")]
    public int Rolls { get; init; } = 1;

    /// <summary>Whether one use can pick the same weighted entry only once.</summary>
    [DisplayName("No repeats")]
    [Description("One use never picks the same weighted entry twice.")]
    public bool NoRepeats { get; init; }

    /// <summary>The rewards of the table.</summary>
    public ImmutableArray<LootTableEntry> Entries
    {
        get => _entries;
        init => _entries = ContentArrays.Normalize(value);
    }
}

/// <summary>
/// One reward of a loot table: an item, another table, or nothing when both are empty.
/// </summary>
public sealed record LootTableEntry
{
    private readonly ImmutableArray<Condition> _conditions = [];

    /// <summary>The item dropped, or <see langword="null"/>.</summary>
    public ContentId<ItemDefinition>? Item { get; init; }

    /// <summary>The table rolled in place of an item, or <see langword="null"/>.</summary>
    public ContentId<LootTableDefinition>? Table { get; init; }

    /// <summary>The share of the pool; zero rolls the entry on its own with <see cref="ChancePerMille"/>.</summary>
    public int Weight { get; init; }

    /// <summary>The chance of an entry without a weight, in parts per thousand; 1000 always drops.</summary>
    public int ChancePerMille { get; init; } = 1000;

    /// <summary>The smallest stack.</summary>
    public int MinAmount { get; init; } = 1;

    /// <summary>The largest stack.</summary>
    public int MaxAmount { get; init; } = 1;

    /// <summary>What the killer has to meet for this entry to count.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get => _conditions;
        init => _conditions = ContentArrays.Normalize(value);
    }
}
