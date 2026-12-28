using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Contracts.Components;

namespace CryBits.Gameplay.Shared.Registration;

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
        game.AddComponent<Position>("rpg.position", ComponentId.Position);
        game.AddComponent<MovementState>("rpg.movement", ComponentId.Movement);
        game.AddComponent<Appearance>("rpg.appearance", ComponentId.Appearance);
        game.AddComponent<ProgressionState>("rpg.progression", ComponentId.Progression);
        game.AddComponent<InventoryState>("rpg.inventory", ComponentId.Inventory);
        game.AddComponent<EquipmentState>("rpg.equipment", ComponentId.Equipment);
        game.AddComponent<VitalPools>();
        game.AddComponent<PlayerProfile>();
        game.AddComponent<NpcState>();
        game.AddComponent<PathFollow>();
        game.AddComponent<Aggro>();
        game.AddComponent<AttackState>();
        game.AddComponent<Spawn>();
        game.AddComponent<ZoneTransfer>();
        game.AddComponent<HotbarState>();
        game.AddComponent<ShopSession>();
        game.AddComponent<BankSession>();
        game.AddComponent<Crafting.CraftingSession>();
        game.AddComponent<Crafting.CraftingJob>();
        game.AddComponent<Crafting.RecipeBook>();
        game.AddComponent<Gathering.GatheringJob>();
        game.AddComponent<Gathering.GatheringNode>();
        game.AddComponent<Professions.ProfessionBook>();
        game.AddComponent<GroundItem>();
        game.AddComponent<DialogueSession>();
        game.AddComponent<QuestLog>();
        game.AddComponent<CustomVitals>();
        game.AddComponent<MapAreaContact>();
        game.AddComponent<ActiveStatuses>();
        game.AddComponent<StatusImmunity>();
        game.AddComponent<PendingLevelReward>();
        game.AddComponent<EventViews>();
        game.AddComponent<NpcMind>();
        game.AddComponent<Emote>();
        game.AddComponent<Social.ProfileCard>();
        game.AddComponent<HiddenNpcs>();
        game.AddComponent<NameStyle>();
        game.AddComponent<TextValues>();
        game.AddComponent<Spellbook>();
        game.AddComponent<Casting>();
        game.AddComponent<AreaState>();
        game.AddComponent<AreaContact>();
        game.AddComponent<AreaView>();
        game.AddComponent<Cutscenes.CutsceneWatch>();
        game.AddComponent<AreaFriends>();
        game.AddComponent<SummonState>();
        game.AddCommand<SetMapNote>();
        game.Add<Spells.SpellsModule>();
        game.Add<Bank.BankModule>();
        game.Add<Chat.ChatModule>();
        game.Add<Combat.CombatModule>();
        game.Add<Crafting.CraftingModule>();
        game.Add<Gathering.GatheringModule>();
        game.Add<Professions.ProfessionModule>();
        game.Add<CryBits.Contracts.Common.CommonModule>();
        game.Add<Cutscenes.CutscenesModule>();
        game.Add<Death.DeathModule>();
        game.Add<Dialogues.DialoguesModule>();
        game.Add<Effects.EffectsModule>();
        game.Add<Areas.AreasModule>();
        game.Add<Summons.SummonsModule>();
        game.Add<Equipment.EquipmentModule>();
        game.Add<Events.EventsModule>();
        game.Add<GroundItems.GroundItemsModule>();
        game.Add<Hotbar.HotbarModule>();
        game.Add<Inventory.InventoryModule>();
        game.Add<Party.PartyModule>();
        game.Add<Progression.ProgressionModule>();
        game.Add<Shops.ShopsModule>();
        game.Add<Social.SocialModule>();
        game.Add<Spawning.SpawningModule>();
        game.Add<Statuses.StatusesModule>();
        game.Add<Trade.TradeModule>();
    }

    /// <summary>The engine's own game, built once.</summary>
    public static GameModel Model { get; } = new GameBuilder().Add<RpgShared>().Build();

    /// <summary>Visits every engine component with its module name and stable number.</summary>
    /// <param name="visitor">The visitor that receives each engine component.</param>
    /// <exception cref="ArgumentNullException"><paramref name="visitor"/> is <see langword="null"/>.</exception>
    public static void VisitComponents(IComponentVisitor visitor) => Model.VisitComponents(visitor);
}
