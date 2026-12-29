using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Crafting;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class CraftingModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<CraftingSession>()
            .AddComponent<CraftingJob>()
            .AddComponent<RecipeBook>()
            .AddCommand<CraftRecipe>()
            .AddCommand<StopCrafting>()
            .AddCommand<CheckRecipes>()
            .AddCommand<CloseCrafting>()
            .AddEvent<CraftingOpenedEvent>()
            .AddEvent<CraftingClosedEvent>()
            .AddEvent<ItemCraftedEvent>()
            .AddEvent<CraftFailedEvent>()
            .AddEvent<RecipeCheckedEvent>()
            .AddEvent<RecipeLearnedEvent>()
            .AddRefusal(CommandRejectionReason.MissingIngredients, "You do not have the materials for that.")
            .AddRefusal(CommandRejectionReason.MissingTool, "You do not have the tool for that.")
            .AddRefusal(CommandRejectionReason.AlreadyKnown, "You already know that.");
    }
}
