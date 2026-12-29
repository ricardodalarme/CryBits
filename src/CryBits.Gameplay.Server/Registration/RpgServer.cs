using CryBits.Contracts.Modules;
using CryBits.Gameplay.Server.Ai;
using CryBits.Gameplay.Server.Areas;
using CryBits.Gameplay.Server.Bank;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Crafting;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Dialogues;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Equipment;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Gathering;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.Hotbar;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Professions;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Quests;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Social;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Spells;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Summons;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Registration;

/// <summary>
/// The single authoritative list of the engine's built-in server modules.
/// </summary>
/// <remarks>
/// <para>
/// Both the production server (<c>ProductionServerZoneLayout</c>) and the deterministic simulation harness
/// (<c>HarnessWorld</c>) build their zone graphs from this module, so tests run the exact same system set
/// as production and modules can order against built-in <c>rpg.*</c> system names.
/// </para>
/// <para>
/// Feature modules resolve their zone services from <see cref="ZoneServices"/> via
/// <see cref="ZoneServiceProvider"/>.
/// </para>
/// </remarks>
public sealed class RpgServer : IServerModule
{
    private readonly Func<IReadOnlyList<Action<ServerBuilder>>, IEnumerable<Action<ServerBuilder>>>? _order;

    /// <summary>Initializes the built-in server module.</summary>
    public RpgServer() { }

    /// <summary>
    /// Initializes the built-in server module with a custom registration order transform, used by tests to
    /// prove that shuffling registration order does not change the system graph or state hash.
    /// </summary>
    /// <param name="order">A transform that reorders the feature registration actions.</param>
    public RpgServer(Func<IReadOnlyList<Action<ServerBuilder>>, IEnumerable<Action<ServerBuilder>>> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        _order = order;
    }

    /// <summary>Builds the default engine-only <see cref="GameModel"/> with <see cref="RpgShared"/> and <see cref="RpgServer"/>.</summary>
    public static GameModel CreateDefaultGame() => new GameBuilder().Add<RpgShared>().AddServer<RpgServer>().Build();

    /// <summary>Creates a <see cref="PlaceRegistry"/> populated with the built-in shop, bank and crafting handlers.</summary>
    /// <param name="variables">Optional variable store for shop conditions.</param>
    /// <param name="parties">Optional party registry for shop conditions.</param>
    /// <param name="day">Optional game day clock.</param>
    /// <param name="stage">Optional event stage for shops opened by events.</param>
    /// <param name="vaults">Optional bank vault coordinator released on close.</param>
    public static PlaceRegistry CreateBuiltInPlaces(
        VariableStore? variables = null,
        PartyRegistry? parties = null,
        IGameDay? day = null,
        EventStage? stage = null,
        IBankVaults? vaults = null
    )
    {
        var registry = new PlaceRegistry();
        registry.Add(new ShopPlaceHandler(variables, parties, day, stage));
        registry.Add(new BankPlaceHandler(vaults));
        registry.Add(new CraftingPlaceHandler());
        return registry;
    }

    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);

        Action<ServerBuilder>[] features =
        [
            static s => s.Game.AddServer<CommonServer>(),
            static s => s.Game.AddServer<ConditionsServer>(),
            static s => s.Game.AddServer<MovementServer>(),
            static s => s.Game.AddServer<MapsServer>(),
            static s => s.Game.AddServer<VitalsServer>(),
            static s => s.Game.AddServer<StatusesServer>(),
            static s => s.Game.AddServer<CombatServer>(),
            static s => s.Game.AddServer<SpellsServer>(),
            static s => s.Game.AddServer<AreasServer>(),
            static s => s.Game.AddServer<AiServer>(),
            static s => s.Game.AddServer<SummonsServer>(),
            static s => s.Game.AddServer<HotbarServer>(),
            static s => s.Game.AddServer<InventoryServer>(),
            static s => s.Game.AddServer<EquipmentServer>(),
            static s => s.Game.AddServer<EffectsServer>(),
            static s => s.Game.AddServer<GroundItemsServer>(),
            static s => s.Game.AddServer<ShopsServer>(),
            static s => s.Game.AddServer<BankServer>(),
            static s => s.Game.AddServer<GatheringServer>(),
            static s => s.Game.AddServer<CraftingServer>(),
            static s => s.Game.AddServer<ProfessionServer>(),
            static s => s.Game.AddServer<DialoguesServer>(),
            static s => s.Game.AddServer<EventsServer>(),
            static s => s.Game.AddServer<CutscenesServer>(),
            static s => s.Game.AddServer<QuestsServer>(),
            static s => s.Game.AddServer<ChatServer>(),
            static s => s.Game.AddServer<SocialServer>(),
            static s => s.Game.AddServer<SpawningServer>(),
            static s => s.Game.AddServer<ProgressionServer>(),
            static s => s.Game.AddServer<DeathServer>(),
            static s => s.Game.AddServer<PartyServer>(),
            static s => s.Game.AddServer<TradeServer>(),
            static s => s.Game.AddServer<SavingServer>(),
        ];

        var ordered = _order is null ? features : _order(features);
        foreach (var register in ordered)
        {
            register(server);
        }
    }
}
