using System.Collections.Immutable;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Crafting;

/// <summary>A number of one item, as a recipe takes or gives it.</summary>
public sealed record RecipeItem
{
    /// <summary>The item. Money is the game's currency item.</summary>
    [Form("Item")]
    public required ContentId<ItemDefinition> Item { get; init; }

    /// <summary>How many.</summary>
    [Form("Amount", Min = 1, Start = 1)]
    public int Amount { get; init; } = 1;
}

/// <summary>What a recipe uses up: a number of one item, or of anything in a category.</summary>
public sealed record RecipeMaterial
{
    /// <summary>The item, or <see langword="null"/> when a category is named instead.</summary>
    [Form("Item", "Fill in this or Category, not both.")]
    public ContentId<ItemDefinition>? Item { get; init; }

    /// <summary>A category whose items, and those of its child categories, all count.</summary>
    [Form("Category", "Any item of this category or of one inside it, such as any wood.")]
    public ContentId<ItemCategoryDefinition>? Category { get; init; }

    /// <summary>How many.</summary>
    [Form("Amount", Min = 1, Start = 1)]
    public int Amount { get; init; } = 1;
}

/// <summary>What can be made: the items a player hands over and the items they get for them.</summary>
[FormType(
    TextKey = "recipe",
    NameHelp = "The name players read in the crafting window.",
    DescriptionHelp = "A short sentence about what the recipe makes.",
    Groups = ["General", "Materials", "Results", "Making"]
)]
[Definition("recipe", List = "recipes", Title = "Recipes")]
public sealed record RecipeDefinition : Definition<RecipeDefinition>
{
    /// <summary>The most different materials, and the most different results, one recipe has.</summary>
    public const int MaxItems = 8;

    /// <summary>The most of one item a recipe takes or gives.</summary>
    public const int MaxAmount = 10_000;

    /// <summary>The longest one item takes to make, in ticks.</summary>
    public const int MaxCraftTicks = 30 * 600;

    /// <summary>The most recipes of one game that must be learned, which is what one character has room for.</summary>
    public const int MaxLearned = 128;

    /// <summary>
    /// Where it is made, or <see langword="null"/> when no crafting place is needed: it is then made anywhere.
    /// </summary>
    [Form("Made at", "The crafting place the recipe needs; empty means it can be made anywhere.", Group = "General")]
    public ContentId<CraftingStationDefinition>? Station { get; init; }

    /// <summary>Whether a character only sees and makes it after learning it.</summary>
    [Form(
        "Must be learned",
        "Players see and make it only after an effect \"learn_recipe\" taught it to them.",
        Group = "General"
    )]
    public bool MustBeLearned { get; init; }

    /// <summary>What is used up.</summary>
    [Form(
        "Materials",
        "What making it uses up. Add the currency item to make it cost money.",
        Group = "Materials",
        Each = "Material"
    )]
    public ImmutableArray<RecipeMaterial> Ingredients
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>What must be carried or worn to make it, and is not used up.</summary>
    [Form(
        "Tools",
        "What the player must have in the bag or wear; it is not used up.",
        Group = "Materials",
        Each = "Tool"
    )]
    public ImmutableArray<RecipeItem> Tools
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>How long making one takes, in ticks; zero makes it at once.</summary>
    [Form(
        "Time",
        "How long making one takes. Zero makes it at once.",
        Group = "Making",
        Min = 0,
        Unit = FormUnit.Ticks
    )]
    public int CraftTicks { get; init; }

    /// <summary>The percentage of attempts that succeed.</summary>
    [Form("Chance to succeed (%)", "How often making it works.", Group = "Making", Min = 1, Max = 100, Start = 100)]
    public int Chance { get; init; } = 100;

    /// <summary>Whether a failed attempt keeps the materials.</summary>
    [Form("Failure keeps materials", "When off, a failed attempt uses the materials up.", Group = "Making")]
    public bool KeepOnFailure { get; init; }

    /// <summary>What the player needs, besides items, to make it.</summary>
    [Form("Making requires", "What the player needs to make it.", Group = "Making")]
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>The profession it trains, or <see langword="null"/> for none.</summary>
    [Form("Profession", "The profession this trains and asks a level of; empty means none.", Group = "Making")]
    public ContentId<ProfessionDefinition>? Profession { get; init; }

    /// <summary>The level of the profession it needs.</summary>
    [Form(
        "Profession level needed",
        "The lowest level of the profession that can do it.",
        Group = "Making",
        Min = 1,
        Start = 1
    )]
    public int ProfessionLevel { get; init; } = 1;

    /// <summary>The experience of the profession it gives.</summary>
    [Form(
        "Profession experience",
        "What doing it once teaches; less the further the character is past the level needed.",
        Group = "Making",
        Min = 0
    )]
    public int ProfessionExperience { get; init; }

    /// <summary>What it makes.</summary>
    [Form("Results", "What the player receives.", Group = "Results", Each = "Result")]
    public ImmutableArray<RecipeItem> Results
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];
}
