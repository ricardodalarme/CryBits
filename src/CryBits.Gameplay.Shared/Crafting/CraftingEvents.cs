using CryBits.Content.Definitions.Crafting;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Crafting;

/// <summary>A fact for one player: a crafting place is now open for them.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Station">The crafting place. Its recipes are in the content.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.craft_opened")]
public readonly partial record struct CraftingOpenedEvent(
    EntityHandle Entity,
    ContentId<CraftingStationDefinition> Station,
    Tick Tick
);

/// <summary>A fact for one player: their crafting place closed, for example because they walked away.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.craft_shut")]
public readonly partial record struct CraftingClosedEvent(EntityHandle Entity, Tick Tick);

/// <summary>A fact for one player: the materials of a recipe became its results.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Recipe">The recipe.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.crafted")]
public readonly partial record struct ItemCraftedEvent(
    EntityHandle Entity,
    ContentId<RecipeDefinition> Recipe,
    Tick Tick
);

/// <summary>A fact for one player: whether they meet what a recipe requires, answering <see cref="CheckRecipes"/>.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Recipe">The recipe.</param>
/// <param name="Allowed">Whether they may make it now.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.craft_checked")]
public readonly partial record struct RecipeCheckedEvent(
    EntityHandle Entity,
    ContentId<RecipeDefinition> Recipe,
    bool Allowed,
    Tick Tick
);

/// <summary>A fact for one player: they learned a recipe.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Recipe">The recipe.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.recipe_learned")]
public readonly partial record struct RecipeLearnedEvent(
    EntityHandle Entity,
    ContentId<RecipeDefinition> Recipe,
    Tick Tick
);

/// <summary>A fact for one player: an attempt at a recipe did not succeed.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Recipe">The recipe.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.craft_failed")]
public readonly partial record struct CraftFailedEvent(
    EntityHandle Entity,
    ContentId<RecipeDefinition> Recipe,
    Tick Tick
);
