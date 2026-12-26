using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// A reusable list of rewards that NPCs share. Entries with a weight form a pool that is picked
/// <see cref="Rolls"/> times; every other entry is rolled on its own.
/// </summary>
[FormType(TextKey = "loot",
    NameHelp = "The name of the table, shown only in the editor.",
    Groups = ["General", "Entries"])]
[Definition("loot-table", List = "lootTables", Title = "Loot")]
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
    [Form("Picks", "How many times one entry is picked from those that have a weight.", Group = "General", Min = 0)]
    public int Rolls { get; init; } = 1;

    /// <summary>Whether one use can pick the same weighted entry only once.</summary>
    [Form("No repeats", "One use never picks the same weighted entry twice.", Group = "General")]
    public bool NoRepeats { get; init; }

    /// <summary>The rewards of the table.</summary>
    [Form("Entries", "An entry with a weight is one choice among the picks. Without a weight it rolls on its own with its chance. No item and no table means nothing.", Group = "Entries")]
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
    [Form("Item")]
    public ContentId<ItemDefinition>? Item { get; init; }

    /// <summary>The table rolled in place of an item, or <see langword="null"/>.</summary>
    [Form("Or table")]
    public ContentId<LootTableDefinition>? Table { get; init; }

    /// <summary>The share of the pool; zero rolls the entry on its own with <see cref="ChancePerMille"/>.</summary>
    [Form("Weight", Min = 0, Start = 0)]
    public int Weight { get; init; }

    /// <summary>The chance of an entry without a weight, in parts per thousand; 1000 always drops.</summary>
    [Form("Chance ‰", Min = 0, Start = 1000)]
    public int ChancePerMille { get; init; } = 1000;

    /// <summary>The smallest stack.</summary>
    [Form("Min", Min = 1, Start = 1)]
    public int MinAmount { get; init; } = 1;

    /// <summary>The largest stack.</summary>
    [Form("Max", Min = 1, Start = 1)]
    public int MaxAmount { get; init; } = 1;

    /// <summary>What the killer has to meet for this entry to count.</summary>
    [Form("Only when")]
    public ImmutableArray<Condition> Conditions
    {
        get => _conditions;
        init => _conditions = ContentArrays.Normalize(value);
    }
}
