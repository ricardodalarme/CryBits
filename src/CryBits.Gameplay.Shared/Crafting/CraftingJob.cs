using CryBits.Content.Definitions.Crafting;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Crafting;

/// <summary>What a player is making right now. Moving or being hit ends it.</summary>
/// <param name="Recipe">The recipe, or empty when nothing is being made.</param>
/// <param name="Remaining">How many are still to be made, the running one included.</param>
/// <param name="StartTick">When the running one started.</param>
/// <param name="FinishTick">When it is done.</param>
/// <param name="Map">The map the player stands on.</param>
/// <param name="At">Where the player stands.</param>
[Component("rpg.crafting_job", SeenBy = Audience.Owner, EveryPlayer = true)]
public readonly record struct CraftingJob(
    ContentId<RecipeDefinition> Recipe,
    int Remaining,
    long StartTick,
    long FinishTick,
    MapId Map,
    WorldPosition At
) : IPlaceBound<CraftingJob>
{
    /// <inheritdoc />
    public static CraftingJob AtNewPlace(CraftingJob value) => default;

    /// <summary>Whether something is being made.</summary>
    public bool IsWorking => !Recipe.IsEmpty;
}
