using CryBits.Content.Definitions.Crafting;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Crafting;

/// <summary>The crafting place a player is at, and where they stood when they opened it.</summary>
/// <param name="Station">The open crafting place, or empty when none is.</param>
/// <param name="Map">The map they stood on.</param>
/// <param name="At">Where they stood; walking away from it closes the window.</param>
/// <param name="Shown">Whether the player was told it opened.</param>
[Component("rpg.crafting_session", SeenBy = Audience.Owner, EveryPlayer = true)]
public readonly record struct CraftingSession(
    ContentId<CraftingStationDefinition> Station,
    MapId Map,
    WorldPosition At,
    bool Shown
) : IPlaceBound<CraftingSession>
{
    /// <inheritdoc />
    public static CraftingSession AtNewPlace(CraftingSession value) => default;

    /// <summary>Whether a crafting place is open.</summary>
    public bool IsOpen => !Station.IsEmpty;
}
