using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Persistence.Records;

namespace CryBits.Server.Accounts.Characters;

/// <summary>
/// A row of the character selection list.
/// </summary>
/// <param name="CharacterId">The character identity.</param>
/// <param name="Name">The display name.</param>
/// <param name="ClassId">The character class.</param>
/// <param name="Level">The character level.</param>
/// <param name="LookId">The saved look, or empty for the class sprite.</param>
/// <param name="Equipment">The worn built-in slots.</param>
/// <param name="CustomEquipment">The worn content-defined slots.</param>
public sealed record CharacterListEntry(
    Guid CharacterId,
    string Name,
    ContentId<ClassDefinition> ClassId,
    int Level,
    Guid LookId = default,
    ImmutableArray<EquipmentSlotState> Equipment = default,
    ImmutableArray<CustomEquipmentSlotState> CustomEquipment = default
);

/// <summary>
/// A request to create a character.
/// </summary>
/// <remarks>
/// The caller supplies the starting placement and content revision; the service validates both and
/// builds the durable document. A creation never guesses a class, zone, or map.
/// </remarks>
/// <param name="DisplayName">The display name shown in game.</param>
/// <param name="ClassId">The character class.</param>
/// <param name="Zone">The starting zone.</param>
/// <param name="Map">The starting map.</param>
/// <param name="Tile">The starting tile.</param>
/// <param name="World">The starting sub-tile position.</param>
/// <param name="Facing">The starting facing.</param>
/// <param name="ContentRevision">The content revision the character is created against.</param>
/// <param name="Level">The starting level.</param>
/// <param name="MaxHp">The starting maximum hit points.</param>
/// <param name="MaxMp">The starting maximum magic points.</param>
/// <param name="Inventory">The items the character starts with.</param>
/// <param name="LookId">The look offered by the class that the character selected, or empty for the fallback sprite.</param>
public sealed record CreateCharacterRequest(
    string DisplayName,
    ContentId<ClassDefinition> ClassId,
    ZoneId Zone,
    MapId Map,
    TilePosition Tile,
    WorldPosition World,
    Direction Facing,
    ContentRevision ContentRevision,
    int Level = 1,
    int MaxHp = 100,
    int MaxMp = 50,
    ImmutableArray<InventorySlotState> Inventory = default,
    Guid LookId = default
);
