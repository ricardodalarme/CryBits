using CryBits.Contracts.Ai;
using CryBits.Contracts.Characters;
using CryBits.Contracts.Chat;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Events;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Quests;
using CryBits.Contracts.Shops;
using CryBits.Contracts.Spawning;
using CryBits.Contracts.Statuses;
using CryBits.Contracts.Vitals;
using CryBits.Contracts.Spells;
using CryBits.Contracts.Components;

namespace CryBits.Contracts.Modules;

/// <summary>
/// The single authoritative list of the engine's own components, registered through the same API games use.
/// Add it when a module reads or writes one of them.
/// </summary>
public sealed class RpgShared : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        VisitSchemas(new BuilderSink(game));
        game.AddCommand<SetMapNote>();
        game.Add<Spells.SpellsModule>();
        game.Add<Chat.ChatModule>();
        game.Add<Combat.CombatModule>();
        game.Add<Common.CommonModule>();
        game.Add<Death.DeathModule>();
        game.Add<Dialogues.DialoguesModule>();
        game.Add<Equipment.EquipmentModule>();
        game.Add<Events.EventsModule>();
        game.Add<GroundItems.GroundItemsModule>();
        game.Add<Hotbar.HotbarModule>();
        game.Add<Inventory.InventoryModule>();
        game.Add<Party.PartyModule>();
        game.Add<Progression.ProgressionModule>();
        game.Add<Shops.ShopsModule>();
        game.Add<Spawning.SpawningModule>();
        game.Add<Statuses.StatusesModule>();
        game.Add<Trade.TradeModule>();
    }

    /// <summary>Visits every engine component with its module name and stable number.</summary>
    /// <param name="visitor">The visitor that receives each engine component.</param>
    /// <exception cref="ArgumentNullException"><paramref name="visitor"/> is <see langword="null"/>.</exception>
    public static void VisitComponents(IComponentVisitor visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        VisitSchemas(new ComponentSink(visitor));
    }

    /// <summary>Visits every engine component with its full schema metadata.</summary>
    internal static void VisitSchemas(IComponentSchemaVisitor visitor)
    {
        visitor.Component<Position>("rpg.position", ComponentId.Position, 28, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<CryBits.Contracts.Movement.MovementState>("rpg.movement", ComponentId.Movement, 36, ComponentFlags.Replicated);
        visitor.Component<VitalPools>("rpg.vitals", ComponentId.Vitals, 16, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<Appearance>("rpg.appearance", ComponentId.Appearance, 40, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<PlayerProfile>("rpg.player_profile", ComponentId.PlayerProfile, 88, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<NpcState>("rpg.npc", ComponentId.NpcState, 40, ComponentFlags.ServerOnly);
        visitor.Component<PathFollow>("rpg.path_follow", ComponentId.PathFollow, 12, ComponentFlags.ServerOnly);
        visitor.Component<Aggro>("rpg.aggro", ComponentId.Aggro, 24, ComponentFlags.ServerOnly);
        visitor.Component<AttackState>("rpg.combat", ComponentId.Combat, 56, ComponentFlags.ServerOnly);
        visitor.Component<ProgressionState>("rpg.progression", ComponentId.Progression, 168, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<Spawn>("rpg.spawn", ComponentId.Spawn, 56, ComponentFlags.ServerOnly);
        visitor.Component<ZoneTransfer>("rpg.zone_transfer", ComponentId.ZoneTransfer, 44, ComponentFlags.ServerOnly);
        visitor.Component<InventoryState>("rpg.inventory", ComponentId.Inventory, 600, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<EquipmentState>("rpg.equipment", ComponentId.Equipment, 320, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<HotbarState>("rpg.hotbar", ComponentId.Hotbar, 200, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<ShopSession>("rpg.shop_session", ComponentId.ShopSession, 20, ComponentFlags.Replicated);
        visitor.Component<GroundItem>("rpg.ground_item", ComponentId.GroundItem, 56, ComponentFlags.Replicated);
        visitor.Component<DialogueSession>("rpg.dialogue_session", ComponentId.DialogueSession, 32, ComponentFlags.ServerOnly);
        visitor.Component<QuestLog>("rpg.quest_log", ComponentId.QuestLog, 4608, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<CustomVitals>("rpg.custom_vitals", ComponentId.CustomVitals, 112, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<MapAreaContact>("rpg.map_area_contact", ComponentId.MapAreaContact, 4, ComponentFlags.ServerOnly);
        visitor.Component<ActiveStatuses>("rpg.active_statuses", ComponentId.ActiveStatuses, 896, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<StatusImmunity>("rpg.status_immunity", ComponentId.StatusImmunity, 128, ComponentFlags.ServerOnly);
        visitor.Component<PendingLevelReward>("rpg.level_reward", ComponentId.PendingLevelReward, 8, ComponentFlags.ServerOnly | ComponentFlags.Persistent);
        visitor.Component<Spellbook>("rpg.spellbook", ComponentId.Spellbook, 768, ComponentFlags.Replicated | ComponentFlags.Persistent);
        visitor.Component<Casting>("rpg.casting", ComponentId.Casting, 336, ComponentFlags.Replicated);
        visitor.Component<EventViews>("rpg.event_views", ComponentId.EventViews, 560, ComponentFlags.Replicated);
        visitor.Component<NpcMind>("rpg.npc_mind", ComponentId.NpcMind, 472, ComponentFlags.ServerOnly);
        visitor.Component<Emote>("rpg.emote", ComponentId.Emote, 48, ComponentFlags.Replicated);
        visitor.Component<HiddenNpcs>("rpg.hidden_npcs", ComponentId.HiddenNpcs, 516, ComponentFlags.ServerOnly);
        visitor.Component<NameStyle>("rpg.name_style", ComponentId.NameStyle, 72, ComponentFlags.Replicated);
        visitor.Component<TextValues>("rpg.text_values", ComponentId.TextValues, 521, ComponentFlags.Replicated);
    }

    private sealed class BuilderSink(GameBuilder game) : IComponentSchemaVisitor
    {
        public void Component<T>(string moduleName, ushort id, int declaredSize, ComponentFlags flags)
            where T : unmanaged => game.AddComponent<T>(moduleName, id);
    }

    private sealed class ComponentSink(IComponentVisitor visitor) : IComponentSchemaVisitor
    {
        public void Component<T>(string moduleName, ushort id, int declaredSize, ComponentFlags flags)
            where T : unmanaged => visitor.Component<T>(moduleName, id);
    }
}

/// <summary>Receives each engine component with its module name, stable identity, size and policy.</summary>
internal interface IComponentSchemaVisitor
{
    void Component<T>(string moduleName, ushort id, int declaredSize, ComponentFlags flags)
        where T : unmanaged;
}
