using CryBits.Contracts.Characters;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Quests;
using InventoryState = CryBits.Contracts.Inventory.InventoryState;
using VitalPools = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Server.Characters;

/// <summary>
/// The component values needed to spawn one player entity.
/// </summary>
/// <remarks>
/// The values are copied from the durable document by <see cref="CharacterStateMapper"/>; nothing here
/// references persistence or the simulation world. Item and vital values are canonical, so a spawn
/// either builds a complete player or fails before creating an entity.
/// </remarks>
/// <param name="Position">The authoritative placement.</param>
/// <param name="Profile">The durable player identity.</param>
/// <param name="Movement">The idle movement state.</param>
/// <param name="Progression">The level and allocated attributes.</param>
/// <param name="Vitals">The current and maximum pools.</param>
/// <param name="Inventory">The inventory slots.</param>
/// <param name="Equipment">The equipment slots.</param>
/// <param name="Hotbar">The hotbar bindings.</param>
/// <param name="QuestLog">The accepted and finished quest entries.</param>
public sealed record PlayerSpawnComponents(
    Position Position,
    PlayerProfile Profile,
    MovementState Movement,
    ProgressionState Progression,
    VitalPools Vitals,
    InventoryState Inventory,
    EquipmentState Equipment,
    HotbarState Hotbar,
    QuestLog QuestLog);
