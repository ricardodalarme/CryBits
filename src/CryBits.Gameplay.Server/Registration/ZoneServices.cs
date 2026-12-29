using CryBits.Contracts.Modules;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Simulation.State;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Registration;

/// <summary>
/// The typed set of per-zone and world-scoped services that built-in server modules resolve when a zone
/// graph is built.
/// </summary>
public sealed record ZoneServices
{
    /// <summary>Initializes the zone services.</summary>
    /// <param name="trades">The zone-scoped trade registry (also the inventory reservation query).</param>
    /// <param name="parties">The world-scoped party registry.</param>
    /// <param name="saveSink">The character snapshot sink.</param>
    /// <param name="effectHandlers">The effect handler registry, or <see langword="null"/> for built-ins.</param>
    /// <param name="itemCustody">The durable ground-item custody port, or <see langword="null"/> when off.</param>
    /// <param name="itemHistory">The item and money history port, or <see langword="null"/> when off.</param>
    /// <param name="chatModeration">The chat moderation query, or <see langword="null"/> when off.</param>
    /// <param name="chatRouting">The chat routing query, or <see langword="null"/> for zone-only routing.</param>
    /// <param name="groundItemOptions">The ground-item lifetime options, or <see langword="null"/> for defaults.</param>
    /// <param name="saveOptions">The character snapshot cadence options, or <see langword="null"/> for defaults.</param>
    /// <param name="fallback">An optional host service provider consulted for any other service type.</param>
    /// <param name="variables">The variable store for character and world variables, or <see langword="null"/> for a new store.</param>
    /// <param name="copy">The map the zone is a copy of; <see langword="null"/> for a shared zone.</param>
    /// <param name="bankVaults">Where banks are kept, or <see langword="null"/> to keep them in memory.</param>
    /// <param name="characterStates">The per-character saved stores, or <see langword="null"/> for fresh defaults.</param>
    public ZoneServices(
        TradeRegistry trades,
        PartyRegistry parties,
        ICharacterSaveSink saveSink,
        EffectHandlerRegistry? effectHandlers = null,
        IItemCustodyJournal? itemCustody = null,
        IItemHistoryJournal? itemHistory = null,
        IChatModerationQuery? chatModeration = null,
        IChatRoutingQuery? chatRouting = null,
        GroundItemOptions? groundItemOptions = null,
        CharacterSaveOptions? saveOptions = null,
        IServiceProvider? fallback = null,
        VariableStore? variables = null,
        ZoneCopy? copy = null,
        IBankVaults? bankVaults = null,
        IReadOnlyList<ICharacterSaveState>? characterStates = null
    )
    {
        ArgumentNullException.ThrowIfNull(trades);
        ArgumentNullException.ThrowIfNull(parties);
        ArgumentNullException.ThrowIfNull(saveSink);

        Trades = trades;
        Parties = parties;
        SaveSink = saveSink;
        EffectHandlers = effectHandlers;
        ItemCustody = itemCustody;
        ItemHistory = itemHistory;
        ChatModeration = chatModeration;
        ChatRouting = chatRouting;
        GroundItemOptions = groundItemOptions ?? new GroundItemOptions();
        SaveOptions = saveOptions;
        Fallback = fallback;
        Variables = variables ?? characterStates?.OfType<VariableStore>().FirstOrDefault() ?? new VariableStore();
        MapNotes = characterStates?.OfType<MapNotesStore>().FirstOrDefault() ?? new MapNotesStore();
        Explored = characterStates?.OfType<ExploredStore>().FirstOrDefault() ?? new ExploredStore();
        QuestHistory = characterStates?.OfType<QuestHistoryStore>().FirstOrDefault() ?? new QuestHistoryStore();
        CutsceneHistory = characterStates?.OfType<CutsceneHistoryStore>().FirstOrDefault()
            ?? new CutsceneHistoryStore();
        ChatCooldowns = characterStates?.OfType<ChatCooldownStore>().FirstOrDefault() ?? new ChatCooldownStore();
        EventState = characterStates?.OfType<EventStateStore>().FirstOrDefault() ?? new EventStateStore();
        CharacterStates = [Variables, MapNotes, Explored, QuestHistory, CutsceneHistory, ChatCooldowns, EventState];
        Copy = copy;
        BankVaults = bankVaults ?? new MemoryBankVaults();
        EventStage = new EventStage();
        Items = new ItemChanges(trades, itemHistory);
    }

    /// <summary>Gets the zone-scoped trade registry.</summary>
    public TradeRegistry Trades { get; }

    /// <summary>Gets the world-scoped party registry.</summary>
    public PartyRegistry Parties { get; }

    /// <summary>Gets the character snapshot sink.</summary>
    public ICharacterSaveSink SaveSink { get; }

    /// <summary>Gets the effect handler registry, or <see langword="null"/> for built-ins.</summary>
    public EffectHandlerRegistry? EffectHandlers { get; }

    /// <summary>Gets the durable ground-item custody port, or <see langword="null"/> when off.</summary>
    public IItemCustodyJournal? ItemCustody { get; }

    /// <summary>Gets the item and money history port, or <see langword="null"/> when off.</summary>
    public IItemHistoryJournal? ItemHistory { get; }

    /// <summary>Gets the chat moderation query, or <see langword="null"/> when off.</summary>
    public IChatModerationQuery? ChatModeration { get; }

    /// <summary>Gets the chat routing query, or <see langword="null"/> for zone-only routing.</summary>
    public IChatRoutingQuery? ChatRouting { get; }

    /// <summary>Gets the ground-item lifetime options.</summary>
    public GroundItemOptions GroundItemOptions { get; }

    /// <summary>Gets the character snapshot cadence options, or <see langword="null"/> for defaults.</summary>
    public CharacterSaveOptions? SaveOptions { get; }

    /// <summary>Gets the optional host service provider consulted for extra services.</summary>
    public IServiceProvider? Fallback { get; }

    /// <summary>Gets the variable store for character and world variables.</summary>
    public VariableStore Variables { get; }

    /// <summary>Gets the per-character map notes store.</summary>
    public MapNotesStore MapNotes { get; }

    /// <summary>Gets the per-character explored map fog store.</summary>
    public ExploredStore Explored { get; }

    /// <summary>Gets the per-character quest history store.</summary>
    public QuestHistoryStore QuestHistory { get; }

    /// <summary>Gets the per-character cutscene history store.</summary>
    public CutsceneHistoryStore CutsceneHistory { get; }

    /// <summary>Gets the per-character chat cooldown store.</summary>
    public ChatCooldownStore ChatCooldowns { get; }

    /// <summary>Gets the per-character event runtime state store.</summary>
    public EventStateStore EventState { get; }

    /// <summary>Gets every per-character saved state store for this zone.</summary>
    public IReadOnlyList<ICharacterSaveState> CharacterStates { get; }

    /// <summary>Gets the map the zone is a copy of, or <see langword="null"/> for a shared zone.</summary>
    public ZoneCopy? Copy { get; }

    /// <summary>Gets the bank vault coordinator.</summary>
    public IBankVaults BankVaults { get; }

    /// <summary>Gets the event stage shared by systems in this zone.</summary>
    public EventStage EventStage { get; }

    /// <summary>Gets the item owner shared by systems in this zone.</summary>
    public ItemChanges Items { get; }

    /// <summary>Gets the optional game day clock supplied by the host.</summary>
    public IGameDay? GameDay => Fallback?.GetService(typeof(IGameDay)) as IGameDay;

    /// <summary>Resolves <see cref="ZoneServices"/> from a zone's service provider, failing clearly when missing.</summary>
    /// <param name="services">The service provider passed when building the zone graph.</param>
    /// <exception cref="ModuleException"><paramref name="services"/> does not supply <see cref="ZoneServices"/>.</exception>
    public static ZoneServices From(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetService(typeof(ZoneServices)) as ZoneServices
            ?? throw new ModuleException("RpgServer: zone services do not provide ZoneServices.");
    }
}

/// <summary>
/// Provides <see cref="ZoneServices"/> (and its individual services for module systems) when a zone graph
/// is built, falling back to an optional host <see cref="IServiceProvider"/>.
/// </summary>
public sealed class ZoneServiceProvider : IServiceProvider
{
    /// <summary>Initializes the provider from a typed <see cref="ZoneServices"/> record.</summary>
    /// <param name="services">The zone services.</param>
    public ZoneServiceProvider(ZoneServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
    }

    /// <summary>Initializes the provider from individual zone services.</summary>
    /// <param name="trades">The zone-scoped trade registry (also the inventory reservation query).</param>
    /// <param name="parties">The world-scoped party registry.</param>
    /// <param name="saveSink">The character snapshot sink.</param>
    /// <param name="effectHandlers">The effect handler registry, or <see langword="null"/> for built-ins.</param>
    /// <param name="itemCustody">The durable ground-item custody port, or <see langword="null"/> when off.</param>
    /// <param name="itemHistory">The item and money history port, or <see langword="null"/> when off.</param>
    /// <param name="chatModeration">The chat moderation query, or <see langword="null"/> when off.</param>
    /// <param name="chatRouting">The chat routing query, or <see langword="null"/> for zone-only routing.</param>
    /// <param name="groundItemOptions">The ground-item lifetime options, or <see langword="null"/> for defaults.</param>
    /// <param name="saveOptions">The character snapshot cadence options, or <see langword="null"/> for defaults.</param>
    /// <param name="fallback">An optional host service provider consulted for any other service type.</param>
    /// <param name="variables">The variable store for character and world variables, or <see langword="null"/> for a new store.</param>
    /// <param name="copy">The map the zone is a copy of; <see langword="null"/> for a shared zone.</param>
    /// <param name="bankVaults">Where banks are kept, or <see langword="null"/> to keep them in memory.</param>
    /// <param name="characterStates">The per-character saved stores, or <see langword="null"/> for fresh defaults.</param>
    public ZoneServiceProvider(
        TradeRegistry trades,
        PartyRegistry parties,
        ICharacterSaveSink saveSink,
        EffectHandlerRegistry? effectHandlers = null,
        IItemCustodyJournal? itemCustody = null,
        IItemHistoryJournal? itemHistory = null,
        IChatModerationQuery? chatModeration = null,
        IChatRoutingQuery? chatRouting = null,
        GroundItemOptions? groundItemOptions = null,
        CharacterSaveOptions? saveOptions = null,
        IServiceProvider? fallback = null,
        VariableStore? variables = null,
        ZoneCopy? copy = null,
        IBankVaults? bankVaults = null,
        IReadOnlyList<ICharacterSaveState>? characterStates = null
    )
        : this(
            new ZoneServices(
                trades,
                parties,
                saveSink,
                effectHandlers,
                itemCustody,
                itemHistory,
                chatModeration,
                chatRouting,
                groundItemOptions,
                saveOptions,
                fallback,
                variables,
                copy,
                bankVaults,
                characterStates
            )
        ) { }

    /// <summary>Gets the underlying typed zone services.</summary>
    public ZoneServices Services { get; }

    /// <inheritdoc />
    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        if (serviceType == typeof(ZoneServices))
        {
            return Services;
        }

        return serviceType switch
        {
            _ when serviceType == typeof(TradeRegistry) || serviceType == typeof(IInventoryReservationQuery) =>
                Services.Trades,
            _ when serviceType == typeof(IBankVaults) => Services.BankVaults,
            _ when serviceType == typeof(ItemChanges) => Services.Items,
            _ when serviceType == typeof(PartyRegistry) => Services.Parties,
            _ when serviceType == typeof(ICharacterSaveSink) => Services.SaveSink,
            _ when serviceType == typeof(EffectHandlerRegistry) => Services.EffectHandlers,
            _ when serviceType == typeof(IItemCustodyJournal) => Services.ItemCustody,
            _ when serviceType == typeof(IItemHistoryJournal) => Services.ItemHistory,
            _ when serviceType == typeof(IChatModerationQuery) => Services.ChatModeration,
            _ when serviceType == typeof(IChatRoutingQuery) => Services.ChatRouting,
            _ when serviceType == typeof(GroundItemOptions) => Services.GroundItemOptions,
            _ when serviceType == typeof(CharacterSaveOptions) => Services.SaveOptions,
            _ when serviceType == typeof(VariableStore) => Services.Variables,
            _ when serviceType == typeof(MapNotesStore) => Services.MapNotes,
            _ when serviceType == typeof(ExploredStore) => Services.Explored,
            _ when serviceType == typeof(QuestHistoryStore) => Services.QuestHistory,
            _ when serviceType == typeof(CutsceneHistoryStore) => Services.CutsceneHistory,
            _ when serviceType == typeof(ChatCooldownStore) => Services.ChatCooldowns,
            _ when serviceType == typeof(EventStateStore) => Services.EventState,
            _ when serviceType == typeof(IReadOnlyList<ICharacterSaveState>) => Services.CharacterStates,
            _ when serviceType == typeof(ZoneCopy) => Services.Copy,
            _ when serviceType == typeof(EventStage) => Services.EventStage,
            _ => Services.Fallback?.GetService(serviceType),
        };
    }
}
