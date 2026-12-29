namespace CryBits.Content.Definitions.Crafting;

/// <summary>
/// A kind of place where recipes are made, such as an anvil or a kitchen. Recipes name the place they
/// need; an NPC, such as the anvil itself or a smith, names the place it offers.
/// </summary>
[FormType(
    TextKey = "crafting_station",
    NameHelp = "The name players read at the top of the crafting window, such as Anvil.",
    DescriptionHelp = "A short note about what is made here.",
    Groups = ["General"]
)]
[Definition("crafting-station", List = "craftingStations", Title = "Crafting places")]
public sealed record CraftingStationDefinition : Definition<CraftingStationDefinition>;
