using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Maps;

/// <summary>
/// The rectangular map area an entity is currently inside, or zero when it is in none.
/// </summary>
/// <param name="AreaId">The map-local identifier of the area, or zero for none.</param>
[Component("rpg.map_area_contact")]
public readonly record struct MapAreaContact(int AreaId) : IPlaceBound<MapAreaContact>
{
    /// <inheritdoc />
    public static MapAreaContact AtNewPlace(MapAreaContact value) => new(0);
}
