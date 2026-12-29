using CryBits.Content.Definitions.Crafting;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Crafting;

/// <summary>Make a recipe, one after another, until the number is reached or something stops it.</summary>
/// <param name="Recipe">The recipe. One that needs a crafting place only works while that place is open.</param>
/// <param name="Count">How many to make, from 1 to <see cref="MaxCount"/>.</param>
[Command("rpg.craft")]
public readonly partial record struct CraftRecipe(ContentId<RecipeDefinition> Recipe, int Count = 1) : ICheckedCommand
{
    /// <summary>The most one request asks for.</summary>
    public const int MaxCount = 999;

    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.NonEmpty(Recipe, nameof(Recipe));
        CommandGuard.Amount(Count, nameof(Count));
        if (Count > MaxCount)
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                $"{nameof(Count)} must be at most {MaxCount}."
            );
        }
    }
}

/// <summary>Stop making, keeping what is already made and the materials not yet used.</summary>
[Command("rpg.craft_stop")]
public readonly partial record struct StopCrafting;

/// <summary>Ask which of the recipes within reach may be made, answered by a <see cref="RecipeCheckedEvent"/> each.</summary>
[Command("rpg.craft_check")]
public readonly partial record struct CheckRecipes;

/// <summary>Leave the open crafting place.</summary>
[Command("rpg.craft_close")]
public readonly partial record struct CloseCrafting;
