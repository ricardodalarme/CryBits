using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Gathering;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Movement;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Professions;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Social;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Shared.Registration;

/// <summary>
/// The single authoritative list of the engine's built-in shared modules, each registered through the same
/// API games use. Add it when a module reads or writes built-in components, commands or events.
/// </summary>
public sealed class RpgShared : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        RpgWindowNames.Add(game);
        game.Add<MovementModule>();
        game.Add<CharactersModule>();
        game.Add<AiModule>();
        game.Add<VitalsModule>();
        game.Add<MapsModule>();
        game.Add<QuestsModule>();
        game.Add<SpellsModule>();
        game.Add<BankModule>();
        game.Add<ChatModule>();
        game.Add<CombatModule>();
        game.Add<CraftingModule>();
        game.Add<GatheringModule>();
        game.Add<ProfessionModule>();
        game.Add<Contracts.Commands.CommandsModule>();
        game.Add<CutscenesModule>();
        game.Add<DeathModule>();
        game.Add<DialoguesModule>();
        game.Add<EffectsModule>();
        game.Add<AreasModule>();
        game.Add<SummonsModule>();
        game.Add<EquipmentModule>();
        game.Add<EventsModule>();
        game.Add<GroundItemsModule>();
        game.Add<HotbarModule>();
        game.Add<InventoryModule>();
        game.Add<PartyModule>();
        game.Add<ProgressionModule>();
        game.Add<ShopsModule>();
        game.Add<SocialModule>();
        game.Add<SpawningModule>();
        game.Add<StatusesModule>();
        game.Add<TradeModule>();
    }

    /// <summary>The engine's own game, built once.</summary>
    public static GameModel Model { get; } = new GameBuilder().Add<RpgShared>().Build();

    /// <summary>Visits every engine component with its module name and stable number.</summary>
    /// <param name="visitor">The visitor that receives each engine component.</param>
    /// <exception cref="ArgumentNullException"><paramref name="visitor"/> is <see langword="null"/>.</exception>
    public static void VisitComponents(IComponentVisitor visitor) => Model.VisitComponents(visitor);
}
