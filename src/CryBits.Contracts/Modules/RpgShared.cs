using CryBits.Contracts.Components;

namespace CryBits.Contracts.Modules;

/// <summary>
/// The engine's own components, registered through the same API games use. Add it when a module reads or
/// writes one of them.
/// </summary>
public sealed class RpgShared : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<Position>("rpg.position", ComponentId.Position)
            .AddComponent<Components.Movement>("rpg.movement", ComponentId.Movement)
            .AddComponent<Vitals>("rpg.vitals", ComponentId.Vitals)
            .AddComponent<Appearance>("rpg.appearance", ComponentId.Appearance)
            .AddComponent<PlayerProfile>("rpg.player_profile", ComponentId.PlayerProfile)
            .AddComponent<NpcState>("rpg.npc", ComponentId.NpcState)
            .AddComponent<PathFollow>("rpg.path_follow", ComponentId.PathFollow)
            .AddComponent<Aggro>("rpg.aggro", ComponentId.Aggro)
            .AddComponent<Combat>("rpg.combat", ComponentId.Combat)
            .AddComponent<Progression>("rpg.progression", ComponentId.Progression)
            .AddComponent<Spawn>("rpg.spawn", ComponentId.Spawn)
            .AddComponent<ZoneTransfer>("rpg.zone_transfer", ComponentId.ZoneTransfer)
            .AddComponent<InventoryState>("rpg.inventory", ComponentId.Inventory)
            .AddComponent<EquipmentState>("rpg.equipment", ComponentId.Equipment)
            .AddComponent<HotbarState>("rpg.hotbar", ComponentId.Hotbar)
            .AddComponent<ShopSession>("rpg.shop_session", ComponentId.ShopSession)
            .AddComponent<GroundItem>("rpg.ground_item", ComponentId.GroundItem)
            .AddComponent<DialogueSession>("rpg.dialogue_session", ComponentId.DialogueSession)
            .AddComponent<QuestLog>("rpg.quest_log", ComponentId.QuestLog)
            .AddComponent<CustomVitals>("rpg.custom_vitals", ComponentId.CustomVitals)
            .AddComponent<MapAreaContact>("rpg.map_area_contact", ComponentId.MapAreaContact);
    }
}
