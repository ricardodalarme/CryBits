using CryBits.Contracts.Modules;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Networking.Security;
using CryBits.Server.Accounts;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Admin;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Metrics;
using CryBits.Server.Moderation;
using CryBits.Server.Operations;
using CryBits.Server.Options;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Saving;
using CryBits.Server.Saving.Ledgers;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Sessions.Drain;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Setup;

/// <summary>
/// Builds the dedicated server graph.
/// </summary>
/// <remarks>
/// <para>
/// This is the only place the server layers are connected. Product assemblies expose no
/// <c>InternalsVisibleTo</c>; tests substitute a seam by replacing its registration, not by reaching into
/// internals.
/// </para>
/// <para>
/// The graph is lazy: resolving it never binds a socket or opens a database. The
/// transport binds in <see cref="ServerRuntime.StartAsync"/> and a scope opens per operation.
/// </para>
/// </remarks>
public static class ServerCompositionExtensions
{
    /// <summary>Registers the server graph over the <c>Server</c> configuration section.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration root.</param>
    /// <returns>The same collection for chaining.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static IServiceCollection AddCryBitsServer(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<ServerOptions>()
            .Bind(configuration.GetSection(ServerOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<ServerOptions>, ServerOptionsValidator>()
        );

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IServerClock, MonotonicServerClock>();
        services.TryAddSingleton<IMonotonicClock, StopwatchMonotonicClock>();
        services.TryAddSingleton<ServerMetrics>();
        services.TryAddSingleton(provider => new ServerTelemetry(
            provider.GetRequiredService<IOptions<ServerOptions>>().Value.Telemetry
        ));
        services.TryAddSingleton<AccountSessionGate>();
        services.TryAddSingleton(provider => new ModerationCache(
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IOptions<ServerOptions>>().Value.CreateTickRate()
        ));
        services.TryAddSingleton<ICharacterModeration>(provider => provider.GetRequiredService<ModerationCache>());
        services.TryAddSingleton<OnlinePlayers>();
        services.TryAddSingleton<AdminTeleportQueue>();
        services.TryAddSingleton<StaffProfileRefreshQueue>();
        services.TryAddSingleton<IBanService>(provider => new BanService(
            provider.GetRequiredService<IPersistenceStoreFactory>(),
            provider.GetRequiredService<TimeProvider>()
        ));

        // The tick recorder joins the server meter. It is a singleton because the host records lag,
        // catch-up, and faulted ticks on the same instruments the runtime disposes with the graph.
        services.TryAddSingleton(static _ => new TickMetrics());

        services.TryAddSingleton<IPersistenceStoreFactory>(provider =>
            EfPersistenceStoreFactory.FromOptions(provider.GetRequiredService<IOptions<ServerOptions>>().Value)
        );
        services.TryAddSingleton<ICharacterPersistenceWorker>(provider => new EfCharacterPersistenceWorker(
            provider.GetRequiredService<IOptions<ServerOptions>>().Value,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<Microsoft.Extensions.Logging.ILogger<EfCharacterPersistenceWorker>>()
        ));

        // The tick boundary debounces in authoritative ticks and never touches a database. The drain path
        // goes through the same boundary so played time and priority are decided in one place.
        services.TryAddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            return new TickCharacterPersistence(
                provider.GetRequiredService<ICharacterPersistenceWorker>(),
                options.CreateTickRate(),
                new TickPersistenceOptions
                {
                    Capacity = options.Persistence.SnapshotQueueCapacity,
                    DebounceSeconds = options.Persistence.SnapshotDebounceSeconds,
                },
                provider.GetRequiredService<TimeProvider>(),
                history: provider.GetService<ItemHistoryWriter>()
            );
        });
        services.TryAddSingleton<ICharacterSaveSink>(provider =>
            provider.GetRequiredService<TickCharacterPersistence>()
        );
        services.TryAddSingleton<IPersistenceTickStep>(provider =>
            provider.GetRequiredService<TickCharacterPersistence>()
        );
        services.TryAddSingleton(provider => new TickCharacterSessionPersistence(
            provider.GetRequiredService<TickCharacterPersistence>()
        ));
        services.TryAddSingleton<ICharacterSessionPersistence>(provider =>
            provider.GetRequiredService<TickCharacterSessionPersistence>()
        );

        services.TryAddSingleton<IPasswordHasher>(provider =>
        {
            var hashing = provider.GetRequiredService<IOptions<ServerOptions>>().Value.PasswordHashing;
            return new Argon2IdPasswordHasher(
                new Argon2Parameters(
                    hashing.MemorySizeKb,
                    hashing.Iterations,
                    hashing.Parallelism,
                    hashing.HashLength,
                    hashing.MaxConcurrentHashes
                )
            );
        });
        services.TryAddSingleton<IAuthenticationService>(provider => new AuthenticationService(
            provider.GetRequiredService<IPersistenceStoreFactory>(),
            provider.GetRequiredService<IPasswordHasher>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IBanService>()
        ));
        services.TryAddSingleton<DeletedCharacters>();
        services.TryAddSingleton<IAccountRecoveryService>(provider => new AccountRecoveryService(
            provider.GetRequiredService<IPersistenceStoreFactory>(),
            provider.GetRequiredService<IPasswordHasher>(),
            provider.GetRequiredService<IAccountSessionTerminator>(),
            provider.GetRequiredService<TimeProvider>(),
            logger: provider.GetService<Microsoft.Extensions.Logging.ILogger<AccountRecoveryService>>(),
            deletedCharacters: provider.GetRequiredService<DeletedCharacters>()
        ));
        services.TryAddSingleton<IRegistrationService>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            return new RegistrationService(
                provider.GetRequiredService<IPersistenceStoreFactory>(),
                provider.GetRequiredService<IPasswordHasher>(),
                options.OpenRegistration,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetService<Microsoft.Extensions.Logging.ILogger<RegistrationService>>(),
                provider.GetRequiredService<IBanService>()
            );
        });
        services.TryAddSingleton<BackupStatusTracker>();
        services.TryAddSingleton<IBackupStatusSource>(provider => provider.GetRequiredService<BackupStatusTracker>());
        services.TryAddSingleton(provider => new ServerBackupService(
            provider.GetRequiredService<IOptions<ServerOptions>>().Value,
            provider.GetRequiredService<BackupStatusTracker>(),
            provider.GetService<Microsoft.Extensions.Logging.ILogger<ServerBackupService>>(),
            provider.GetRequiredService<TimeProvider>()
        ));
        services.AddHostedService(provider => new BackupScheduler(
            provider.GetRequiredService<ServerBackupService>(),
            provider.GetRequiredService<IOptions<ServerOptions>>().Value,
            provider.GetService<Microsoft.Extensions.Logging.ILogger<BackupScheduler>>(),
            provider.GetRequiredService<TimeProvider>()
        ));
        services.TryAddSingleton(provider =>
        {
            var persistence = provider.GetRequiredService<TickCharacterPersistence>();
            return new CharacterClaims(persistence.HasPendingSave, isLingering: persistence.Roster.IsLingering);
        });
        services.TryAddSingleton<ICharacterService, CharacterService>();
        services.TryAddSingleton<ISessionDrainSteps, SessionDrainer>();

        // The game is loaded when the graph is built, so a broken folder or module stops startup before anything listens.
        services.TryAddSingleton(provider =>
        {
            var game = provider.GetRequiredService<IOptions<ServerOptions>>().Value.Game;
            return ServerGameState.Load(game);
        });
        services.TryAddSingleton(provider => provider.GetRequiredService<ServerGameState>().Readiness);
        services.TryAddSingleton(provider => provider.GetRequiredService<ServerGameState>().Model);
        services.TryAddSingleton<IContentReadiness>(provider => provider.GetRequiredService<ContentHost>());
        services.TryAddSingleton<ISnapshotService, SnapshotService>();
        services.TryAddSingleton<IZoneBaselines>(provider => provider.GetRequiredService<ISnapshotService>());
        services.TryAddSingleton<UtcGameDay>();
        services.TryAddSingleton<IGameDay>(provider => provider.GetRequiredService<UtcGameDay>());
        services.TryAddSingleton<WorldRuntime>();
        services.TryAddSingleton<IWorldRuntime>(provider => provider.GetRequiredService<WorldRuntime>());
        services.TryAddSingleton<IWorldEntryGate>(provider => provider.GetRequiredService<WorldRuntime>());

        services.TryAddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            var timeProvider = provider.GetRequiredService<TimeProvider>();
            var startUtcMs = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
            return new ConnectTokenAuthority(
                startUtcMs,
                options.Network.ConnectTokenLifetimeSeconds * 1000L,
                options.Network.MaxTokenHistory,
                options.Network.MaxPendingTokensPerAccount
            );
        });
        services.TryAddSingleton<IServerTransportFactory>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            var clock = provider.GetRequiredService<IServerClock>();
            return new UdpServerTransportFactory(
                options.Network,
                options.MaxSessions,
                provider.GetRequiredService<ConnectTokenAuthority>(),
                provider.GetRequiredService<TimeProvider>(),
                () => clock.NowMilliseconds
            );
        });
        services.TryAddSingleton(provider => new LoginEndpoint(
            provider.GetRequiredService<IOptions<ServerOptions>>().Value,
            provider.GetRequiredService<ConnectTokenAuthority>(),
            provider.GetRequiredService<IAuthenticationService>(),
            provider.GetService<IRegistrationService>(),
            provider.GetService<IAccountRecoveryService>(),
            provider.GetService<IBanService>(),
            provider.GetRequiredService<GameModel>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<Microsoft.Extensions.Logging.ILogger<LoginEndpoint>>()
        ));
        services.TryAddSingleton<IServerLoginEndpoint>(provider => provider.GetRequiredService<LoginEndpoint>());
        services.TryAddSingleton<ISessionActorFactory>(provider => new ServerSessionActorFactory(
            provider.GetRequiredService<IServerClock>(),
            provider.GetRequiredService<ISessionDrainSteps>(),
            provider.GetRequiredService<ISessionCommandSink>(),
            provider.GetRequiredService<IWorldEntryGate>(),
            provider.GetRequiredService<ICharacterService>(),
            provider.GetRequiredService<IWorldRuntime>(),
            provider.GetRequiredService<IContentReadiness>(),
            provider.GetRequiredService<ICharacterSpawnRequestSink>(),
            provider.GetRequiredService<IOptions<ServerOptions>>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>(),
            provider.GetRequiredService<ServerMetrics>(),
            provider.GetRequiredService<CharacterClaims>(),
            provider.GetRequiredService<GameModel>(),
            provider.GetRequiredService<AccountSessionGate>(),
            () => provider.GetRequiredService<IAdminService>(),
            provider.GetRequiredService<IBanService>(),
            provider.GetRequiredService<IPersistenceStoreFactory>()
        ));
        services.TryAddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            var capacity = Math.Clamp(options.SessionInboxCapacity * 4, 256, 65_536);
            return new SessionCommandQueue(capacity);
        });
        services.TryAddSingleton<ISessionCommandSink>(provider => provider.GetRequiredService<SessionCommandQueue>());
        services.TryAddSingleton<ISessionCommandSource>(provider => provider.GetRequiredService<SessionCommandQueue>());
        services.TryAddSingleton<ISessionCommandIngress>(provider =>
            provider.GetRequiredService<SessionCommandQueue>()
        );
        services.TryAddSingleton(provider => new SessionManager(
            provider.GetRequiredService<ISessionActorFactory>(),
            provider.GetRequiredService<IOptions<ServerOptions>>().Value.MaxSessions,
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SessionManager>>(),
            metrics: provider.GetRequiredService<ServerMetrics>(),
            accountGate: provider.GetRequiredService<AccountSessionGate>()
        ));
        services.TryAddSingleton<ISessionManager>(provider => provider.GetRequiredService<SessionManager>());
        services.TryAddSingleton<IAccountSessionTerminator>(provider => provider.GetRequiredService<SessionManager>());
        services.TryAddSingleton<IAdminAuthorization, RoleAdminAuthorization>();
        services.TryAddSingleton<IContentReloadSource>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            return new GameContentReloadSource(
                options.Game,
                provider.GetRequiredService<GameModel>(),
                provider.GetService<Microsoft.Extensions.Logging.ILogger<GameContentReloadSource>>()
            );
        });
        services.TryAddSingleton<IAdminService>(provider =>
        {
            var content = provider.GetRequiredService<ContentHost>();
            return new AdminService(
                provider.GetRequiredService<ISessionManager>(),
                provider.GetRequiredService<IWorldRuntime>(),
                provider.GetRequiredService<IAccountRecoveryService>(),
                provider.GetRequiredService<IAdminAuthorization>(),
                provider.GetService<Microsoft.Extensions.Logging.ILogger<AdminService>>(),
                provider.GetRequiredService<IPersistenceStoreFactory>(),
                provider.GetRequiredService<IBanService>(),
                provider.GetRequiredService<ModerationCache>(),
                provider.GetRequiredService<AdminTeleportQueue>(),
                provider.GetRequiredService<TickCharacterPersistence>(),
                content,
                provider.GetRequiredService<IContentReloadSource>(),
                provider.GetRequiredService<ServerTelemetry>(),
                provider.GetRequiredService<TimeProvider>(),
                tickControl: provider.GetRequiredService<TickLoop>(),
                development: provider.GetRequiredService<IOptions<ServerOptions>>().Value.Development,
                staffProfiles: provider.GetRequiredService<StaffProfileRefreshQueue>()
            );
        });

        // The tick graph. The gameplay decoder is the real generated adapter (ADR-056): it resolves the
        // actor from the observer's reverse alias map and enforces the sequenced decode overload. The
        // unbound placeholder is deliberately not registered, so a host cannot silently keep rejecting
        // every command while reporting that the channel is bound.
        services.TryAddSingleton(static provider => new PartyMapCopyGroups(
            provider.GetRequiredService<PartyRegistry>()
        ));
        services.TryAddSingleton<IGroupMembership>(provider => provider.GetRequiredService<PartyMapCopyGroups>());
        services.TryAddSingleton(provider => new InterestManager(
            game: provider.GetRequiredService<GameModel>().Server(),
            groups: provider.GetRequiredService<IGroupMembership>()
        ));
        services.TryAddSingleton(provider => new ModuleCommandDecoder(provider.GetRequiredService<GameModel>()));
        services.TryAddSingleton(provider => new ModuleEventDispatcher(provider.GetRequiredService<GameModel>()));
        services.TryAddSingleton<ICommandMessageDecoder>(provider => new GameplayCommandMessageDecoder(
            provider.GetRequiredService<InterestManager>(),
            modules: provider.GetRequiredService<ModuleCommandDecoder>()
        ));

        // The durability ports the gameplay layout needs. Nothing drains them yet: the outbox
        // wiring is the persistence worker's job, and the tick must never block on storage. They
        // are registered as singletons so a drain step can be attached without re-composing the layout.
        services.TryAddSingleton<ITradeJournal>(provider =>
            provider.GetRequiredService<TickCharacterPersistence>().Trades
        );
        services.TryAddSingleton<IItemCustodyJournal>(provider =>
            provider.GetRequiredService<TickCharacterPersistence>().Ledger
        );
        services.TryAddSingleton(provider => provider.GetRequiredService<TickCharacterPersistence>().Banks);
        services.TryAddSingleton<ServerItemHistoryJournal>();
        services.TryAddSingleton<IItemHistoryJournal>(provider =>
            provider.GetRequiredService<ServerItemHistoryJournal>()
        );
        services.TryAddSingleton(provider => new ItemHistoryWriter(
            provider.GetRequiredService<ServerItemHistoryJournal>(),
            provider.GetRequiredService<IPersistenceStoreFactory>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<Microsoft.Extensions.Logging.ILogger<ItemHistoryWriter>>()
        ));
        services.AddHostedService(provider => provider.GetRequiredService<ItemHistoryWriter>());
        // One explicit world-scoped party registry is shared by the zones, the presence sink, and the spawn
        // producer. It is a service seam rather than a cast on the zone layout, so an alternate layout never
        // silently borrows or drops the production registry.
        services.TryAddSingleton(static _ => new PartyRegistry(PartyRules.Default));

        // The production gameplay layout: the full component registry, the merged W4 system graph, and one
        // factory per configured zone. It replaces the empty layout, which stays available for a host or a
        // test that deliberately simulates nothing. The concrete registration is shared so the presence seam
        // below reports to the very party registry the zones' party systems use.
        // One store for the world: every zone ticks on the same thread, and a character keeps its variables
        // when it changes zones.
        services.TryAddSingleton(static _ => new VariableStore());
        services.TryAddSingleton(static _ => new MapNotesStore());
        services.TryAddSingleton(static _ => new ExploredStore());
        services.TryAddSingleton(static _ => new QuestHistoryStore());
        services.TryAddSingleton(static _ => new CutsceneHistoryStore());
        services.TryAddSingleton(static _ => new ChatCooldownStore());
        services.TryAddSingleton(static _ => new EventStateStore());

        // Per-character saved stores (captured/restored/undone without naming features in the save loop).
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ICharacterSaveState, VariableStore>(static provider =>
                provider.GetRequiredService<VariableStore>()
            )
        );
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ICharacterSaveState, MapNotesStore>(static provider =>
                provider.GetRequiredService<MapNotesStore>()
            )
        );
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ICharacterSaveState, ExploredStore>(static provider =>
                provider.GetRequiredService<ExploredStore>()
            )
        );
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ICharacterSaveState, QuestHistoryStore>(static provider =>
                provider.GetRequiredService<QuestHistoryStore>()
            )
        );
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ICharacterSaveState, CutsceneHistoryStore>(static provider =>
                provider.GetRequiredService<CutsceneHistoryStore>()
            )
        );
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ICharacterSaveState, ChatCooldownStore>(static provider =>
                provider.GetRequiredService<ChatCooldownStore>()
            )
        );
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ICharacterSaveState, EventStateStore>(static provider =>
                provider.GetRequiredService<EventStateStore>()
            )
        );

        // The state that belongs to no entity: saved, hashed and replayed through one contract.
        // Each is added once by its own type, so composing twice does not save it twice.
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ISavedState, PartyRegistry>(static provider =>
                provider.GetRequiredService<PartyRegistry>()
            )
        );
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ISavedState, VariableStore>(static provider =>
                provider.GetRequiredService<VariableStore>()
            )
        );
        services.TryAddSingleton(static provider => new SavedStates(provider.GetServices<ISavedState>()));

        services.TryAddSingleton(provider =>
            ProductionServerZoneLayout.Create(
                provider.GetRequiredService<IOptions<ServerOptions>>().Value,
                provider.GetRequiredService<ICharacterSaveSink>(),
                provider.GetRequiredService<ITradeJournal>(),
                provider.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>(),
                provider.GetRequiredService<PartyRegistry>(),
                provider.GetRequiredService<ContentHost>().Snapshot,
                effectHandlers: provider.GetService<EffectHandlerRegistry>(),
                modules: provider.GetRequiredService<GameModel>().Server(),
                services: provider,
                itemCustody: provider.GetRequiredService<IItemCustodyJournal>(),
                bankVaults: provider.GetRequiredService<BankLedger>(),
                itemHistory: provider.GetRequiredService<IItemHistoryJournal>(),
                variables: provider.GetRequiredService<VariableStore>(),
                characterStates: [.. provider.GetServices<ICharacterSaveState>()]
            )
        );
        services.TryAddSingleton<IZoneLayout>(provider => provider.GetRequiredService<ProductionServerZoneLayout>());

        // A released character is reported to the world-scoped party registry, or a disconnected member would
        // stay online in a registry no tick repairs.
        services.TryAddSingleton<ISessionPresenceSink>(provider => new PartySessionPresence(
            provider.GetRequiredService<PartyRegistry>()
        ));

        // The tick-boundary spawn queue is shared by the session actors (producer) and the tick host (drain).
        services.TryAddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            var capacity = Math.Clamp(options.MaxSessions * 4, 64, 65_536);
            return new CharacterSpawnQueue(capacity);
        });
        services.TryAddSingleton<ICharacterSpawnRequestSink>(provider =>
            provider.GetRequiredService<CharacterSpawnQueue>()
        );

        // The spawn producer materializes the selected character into the zone world and restores its party
        // into the same explicit world-scoped registry the presence sink and production zone systems use.
        services.TryAddSingleton<ICharacterSpawner>(provider => new CharacterSpawner(
            CharacterSpawnHooks.Create(
                provider.GetRequiredService<PartyRegistry>(),
                provider.GetRequiredService<VariableStore>(),
                [.. provider.GetServices<ICharacterSaveState>()]
            ),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<CharacterSpawner>>(),
            provider.GetRequiredService<IOptions<ServerOptions>>().Value.CreateTickRate()
        ));

        // The layout is the seam a host (or a test) replaces to supply its gameplay system set; an empty
        // layout is explicit, so a server that simulates no zone reports zero zones instead of inventing one.
        services.TryAddSingleton(provider =>
        {
            var loggerFactory = provider.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>();
            var server = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            return TickLoopBuilder.Build(
                provider.GetRequiredService<ISessionManager>(),
                provider.GetRequiredService<IWorldRuntime>(),
                provider.GetRequiredService<ContentHost>(),
                provider.GetRequiredService<IZoneLayout>(),
                provider.GetRequiredService<InterestManager>(),
                provider.GetRequiredService<ISessionCommandSource>(),
                provider.GetRequiredService<ICommandMessageDecoder>(),
                provider.GetRequiredService<TickCharacterPersistence>(),
                provider.GetRequiredService<ISnapshotService>(),
                provider.GetRequiredService<IMonotonicClock>(),
                provider.GetRequiredService<ServerMetrics>(),
                provider.GetRequiredService<IOptions<ServerOptions>>(),
                loggerFactory,
                tickMetrics: provider.GetRequiredService<TickMetrics>(),
                presence: provider.GetRequiredService<ISessionPresenceSink>(),
                spawnRequests: provider.GetRequiredService<CharacterSpawnQueue>(),
                spawner: provider.GetRequiredService<ICharacterSpawner>(),
                recorder: server.Development && server.Record.Length > 0 ? new TickRecorder(server.Record) : null,
                gameDay: provider.GetRequiredService<UtcGameDay>(),
                moduleEvents: provider.GetRequiredService<ModuleEventDispatcher>(),
                parties: provider.GetRequiredService<PartyRegistry>(),
                adminTeleports: provider.GetRequiredService<AdminTeleportQueue>(),
                claims: provider.GetRequiredService<CharacterClaims>(),
                variables: provider.GetRequiredService<VariableStore>(),
                states: provider.GetRequiredService<SavedStates>(),
                game: provider.GetRequiredService<GameModel>().Server(),
                deletedCharacters: provider.GetRequiredService<DeletedCharacters>(),
                online: provider.GetRequiredService<OnlinePlayers>(),
                staffProfiles: provider.GetRequiredService<StaffProfileRefreshQueue>(),
                moderation: provider.GetRequiredService<ModerationCache>(),
                characterStates: [.. provider.GetServices<ICharacterSaveState>()]
            );
        });
        services.TryAddSingleton<IServerTickHost>(provider => provider.GetRequiredService<TickLoop>());
        services.TryAddSingleton<ITickControl>(provider => provider.GetRequiredService<TickLoop>());

        // The health reader resolves the loop through the same instance the runtime owns. The registration is
        // a Try* one so composing the server twice does not append a second entry: the runtime sums the
        // collection, and a duplicate would report every faulted tick twice.
        services.TryAddSingleton<ITickHealth>(provider => provider.GetRequiredService<TickLoop>());

        services.TryAddSingleton(static provider => new SavedStateService(
            provider.GetRequiredService<SavedStates>(),
            provider.GetRequiredService<IPersistenceStoreFactory>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SavedStateService>>()
        ));
        services.AddHostedService(static provider => provider.GetRequiredService<SavedStateService>());

        services.TryAddSingleton<ServerRuntime>();
        services.AddHostedService(provider => provider.GetRequiredService<ServerRuntime>());

        return services;
    }
}
