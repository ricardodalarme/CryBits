using System.Collections.Immutable;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Crafting;

/// <summary>Something players take items from, such as a tree, a vein or a herb patch.</summary>
[FormType(
    TextKey = "gathering",
    NameHelp = "The name players read while gathering.",
    DescriptionHelp = "A short sentence about the spot.",
    Groups = ["General", "Gathering", "Results", "After"]
)]
[Definition("gathering-spot", List = "gatheringSpots", Title = "Gathering spots")]
public sealed record GatheringDefinition : Definition<GatheringDefinition>
{
    /// <summary>The longest one gathering takes, in ticks.</summary>
    public const int MaxTicks = 30 * 600;

    /// <summary>The most often a spot can be gathered before it is empty.</summary>
    public const int MaxUses = 1000;

    /// <summary>The longest a spot stays empty, in seconds.</summary>
    public const int MaxBackSeconds = 7 * 24 * 60 * 60;

    /// <summary>What must be carried or worn, or <see langword="null"/> for bare hands.</summary>
    [Form("Tool", "The item the player must have in the bag or wear; empty means bare hands.", Group = "Gathering")]
    public ContentId<ItemDefinition>? Tool { get; init; }

    /// <summary>How long one gathering takes, in ticks.</summary>
    [Form(
        "Time (ticks)",
        "How long one gathering takes (30 ticks = 1 second).",
        Group = "Gathering",
        Min = 1,
        Start = 60
    )]
    public int Ticks { get; init; } = 60;

    /// <summary>What the player needs, besides the tool.</summary>
    [Form("Gathering requires", "What the player needs to gather here.", Group = "Gathering")]
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>The profession it trains, or <see langword="null"/> for none.</summary>
    [Form("Profession", "The profession this trains and asks a level of; empty means none.", Group = "Gathering")]
    public ContentId<ProfessionDefinition>? Profession { get; init; }

    /// <summary>The level of the profession it needs.</summary>
    [Form(
        "Profession level needed",
        "The lowest level of the profession that can do it.",
        Group = "Gathering",
        Min = 1,
        Start = 1
    )]
    public int ProfessionLevel { get; init; } = 1;

    /// <summary>The experience of the profession it gives.</summary>
    [Form(
        "Profession experience",
        "What doing it once teaches; less the further the character is past the level needed.",
        Group = "Gathering",
        Min = 0
    )]
    public int ProfessionExperience { get; init; }

    /// <summary>What every gathering gives.</summary>
    [Form("Always gives", "What the player receives every time.", Group = "Results", Each = "Result")]
    public ImmutableArray<RecipeItem> Results
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>A loot table rolled on top of what is always given.</summary>
    [Form("Also rolls", "A loot table rolled each time, for chances and rare finds.", Group = "Results")]
    public ContentId<LootTableDefinition>? Loot { get; init; }

    /// <summary>How often it can be gathered before it is empty.</summary>
    [Form("Uses", "How many times it can be gathered before it is empty.", Group = "After", Min = 1, Start = 1)]
    public int Uses { get; init; } = 1;

    /// <summary>How long it stays empty, in seconds.</summary>
    [Form("Back after (seconds)", "How long it stays empty.", Group = "After", Min = 1, Start = 60)]
    public int BackSeconds { get; init; } = 60;

    /// <summary>The sprite of the spot while it is empty, or empty to keep its usual one.</summary>
    [Form("Empty picture", "The sprite drawn while it is empty; without one it looks the same.", Group = "After")]
    public AssetId EmptyPicture { get; init; }
}
