using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Testing.Scenarios;

/// <summary>
/// A deterministic player spawn of a scenario.
/// </summary>
/// <remarks>
/// Every value is explicit, including the durable <see cref="EntityKey"/> and the map, so two runs of the
/// same scenario create the same entity in the same slot with the same components. The harness never mints a
/// key inside the tick.
/// </remarks>
/// <param name="Key">The durable identity of the player.</param>
/// <param name="Map">The map the player starts on.</param>
/// <param name="Tile">The tile the player starts on.</param>
/// <param name="Name">The character name.</param>
/// <param name="Class">The class definition the character follows.</param>
/// <param name="Inventory">The starting inventory.</param>
/// <param name="Equipment">The starting equipment.</param>
/// <param name="Hotbar">The starting hotbar bindings.</param>
/// <param name="Hp">The starting hit points.</param>
/// <param name="Mp">The starting magic points.</param>
/// <param name="MaxHp">The maximum hit points.</param>
/// <param name="MaxMp">The maximum magic points.</param>
/// <param name="Experience">The starting experience total.</param>
/// <param name="Level">The starting level.</param>
public sealed record PlayerSpawn(
    EntityKey Key,
    MapId Map,
    TilePosition Tile,
    string Name,
    ContentId<ClassDefinition> Class,
    InventoryState Inventory,
    EquipmentState Equipment,
    HotbarState Hotbar,
    int Hp,
    int Mp,
    int MaxHp,
    int MaxMp,
    long Experience,
    int Level
);

/// <summary>
/// A deterministic non-player character spawn of a scenario.
/// </summary>
/// <param name="Key">The durable identity of the NPC.</param>
/// <param name="Map">The map the NPC starts on.</param>
/// <param name="Tile">The tile the NPC starts on.</param>
/// <param name="Definition">The NPC definition the entity is spawned from.</param>
/// <param name="Hp">The starting hit points.</param>
/// <param name="MaxHp">The maximum hit points.</param>
/// <param name="RespawnSeconds">The authored respawn delay of the spawn binding, in seconds.</param>
public sealed record NpcSpawn(
    EntityKey Key,
    MapId Map,
    TilePosition Tile,
    ContentId<NpcDefinition> Definition,
    int Hp,
    int MaxHp,
    int RespawnSeconds
);

/// <summary>
/// A deterministic ground-item spawn of a scenario.
/// </summary>
/// <remarks>
/// A ground stack is non-collidable, so a scenario may place one on an occupied tile. Creation is explicit
/// instead of going through a drop command, which lets a scenario seed authored ground state at a fixed tick.
/// </remarks>
/// <param name="Key">The durable identity of the ground-item entity.</param>
/// <param name="Map">The map the stack lies on.</param>
/// <param name="Tile">The tile the stack lies on.</param>
/// <param name="Item">The item definition the stack holds.</param>
/// <param name="Amount">The number of items in the stack; must be positive.</param>
/// <param name="DespawnTick">The inclusive expiry tick, or zero when the stack never expires.</param>
public sealed record GroundItemSpawn(
    EntityKey Key,
    MapId Map,
    TilePosition Tile,
    ContentId<ItemDefinition> Item,
    int Amount,
    long DespawnTick
);
