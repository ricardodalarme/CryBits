using CryBits.Server.Admin;
using CryBits.Server.Auth;
using CryBits.Server.Characters;
using CryBits.Server.Content;
using CryBits.Server.Ingress;
using CryBits.Server.Interest;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Server.Snapshots;
using CryBits.Server.Ticking;
using CryBits.Server.World;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Snapshots;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Composition;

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
    public static IServiceCollection AddCryBitsServer(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<ServerOptions>()
            .Bind(configuration.GetSection(ServerOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<ServerOptions>, ServerOptionsValidator>());

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IServerClock, MonotonicServerClock>();
        services.TryAddSingleton<IMonotonicClock, StopwatchMonotonicClock>();
        services.TryAddSingleton<ServerMetrics>();

        // The tick recorder joins the server meter. It is a singleton because the host records lag,
        // catch-up, and faulted ticks on the same instruments the runtime disposes with the graph.
        services.TryAddSingleton(static _ => new TickMetrics());

        services.TryAddSingleton<IPersistenceStoreFactory>(provider =>
            EfPersistenceStoreFactory.FromOptions(
                provider.GetRequiredService<IOptions<ServerOptions>>().Value));
        services.TryAddSingleton<ICharacterPersistenceWorker>(provider =>
            new EfCharacterPersistenceWorker(
                provider.GetRequiredService<IOptions<ServerOptions>>().Value,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetService<Microsoft.Extensions.Logging.ILogger<EfCharacterPersistenceWorker>>()));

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
                provider.GetRequiredService<TimeProvider>());
        });
        services.TryAddSingleton<ICharacterSnapshotSink>(provider =>
            provider.GetRequiredService<TickCharacterPersistence>());
        services.TryAddSingleton<IPersistenceTickStep>(provider =>
            provider.GetRequiredService<TickCharacterPersistence>());
        services.TryAddSingleton(provider =>
            new TickCharacterSessionPersistence(provider.GetRequiredService<TickCharacterPersistence>()));
        services.TryAddSingleton<ICharacterSessionPersistence>(provider =>
            provider.GetRequiredService<TickCharacterSessionPersistence>());

        services.TryAddSingleton<IPasswordHasher>(provider =>
        {
            var hashing = provider.GetRequiredService<IOptions<ServerOptions>>().Value.PasswordHashing;
            return new Argon2IdPasswordHasher(
                new Argon2Parameters(
                    hashing.MemorySizeKb,
                    hashing.Iterations,
                    hashing.Parallelism,
                    hashing.HashLength,
                    hashing.MaxConcurrentHashes));
        });
        services.TryAddSingleton<IAuthenticationService, AuthenticationService>();
        services.TryAddSingleton<IPartyService, PartyService>();
        services.TryAddSingleton<ICharacterService, CharacterService>();
        services.TryAddSingleton<ITradeSessionRegistry, TradeSessionRegistry>();
        services.TryAddSingleton<ISessionDrainSteps, SessionDrainer>();

        services.TryAddSingleton<ContentReadinessState>();
        services.TryAddSingleton<IContentReadiness>(provider => provider.GetRequiredService<ContentReadinessState>());
        services.TryAddSingleton<ISnapshotService, SnapshotService>();
        services.TryAddSingleton<WorldRuntime>();
        services.TryAddSingleton<IWorldRuntime>(provider => provider.GetRequiredService<WorldRuntime>());
        services.TryAddSingleton<IWorldEntryGate>(provider => provider.GetRequiredService<WorldRuntime>());

        // The live content agent (W7-G) is composed only when a content service is configured, so a host
        // without one reports no agent instead of a permanently idle seam. The dedicated Content section
        // wins; an unset endpoint falls back to the server section so an existing deployment keeps working.
        var contentSection = configuration.GetSection(ContentAgentOptions.SectionName);
        var contentEndpoint = contentSection[nameof(ContentAgentOptions.Endpoint)];
        if (string.IsNullOrWhiteSpace(contentEndpoint))
        {
            contentEndpoint = configuration[
                $"{ServerOptions.SectionName}:{nameof(ServerOptions.ContentServiceEndpoint)}"];
        }

        if (!string.IsNullOrWhiteSpace(contentEndpoint))
        {
            services.AddOptions<ContentAgentOptions>()
                .Bind(contentSection)
                .PostConfigure(options =>
                {
                    if (string.IsNullOrWhiteSpace(options.Endpoint))
                    {
                        options.Endpoint = contentEndpoint;
                    }
                });
            services.TryAddSingleton(provider => provider.GetRequiredService<IOptions<ContentAgentOptions>>().Value);
            services.TryAddSingleton<IContentBundleDecoder, ContentBundleDecoder>();
            services.TryAddSingleton<ILiveContentSource>(provider =>
                new ContentServiceLiveSource(provider.GetRequiredService<ContentAgentOptions>()));
            services.TryAddSingleton<ContentAgentMetrics>();
            services.TryAddSingleton<ContentAgent>();
            services.TryAddSingleton<IContentAgent>(provider => provider.GetRequiredService<ContentAgent>());
        }

        services.TryAddSingleton<IServerTransportFactory>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            return new UdpServerTransportFactory(options.Network, options.MaxSessions);
        });
        services.TryAddSingleton<ISessionActorFactory, ServerSessionActorFactory>();
        services.TryAddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            var capacity = Math.Clamp(options.SessionInboxCapacity * 4, 256, 65_536);
            return new SessionCommandQueue(capacity);
        });
        services.TryAddSingleton<ISessionCommandSink>(provider =>
            provider.GetRequiredService<SessionCommandQueue>());
        services.TryAddSingleton<ISessionCommandSource>(provider =>
            provider.GetRequiredService<SessionCommandQueue>());
        services.TryAddSingleton<ISessionCommandIngress>(provider =>
            provider.GetRequiredService<SessionCommandQueue>());
        services.TryAddSingleton<ISessionManager>(provider =>
            new SessionManager(
                provider.GetRequiredService<ISessionActorFactory>(),
                provider.GetRequiredService<IOptions<ServerOptions>>().Value.MaxSessions,
                provider.GetRequiredService<IServerClock>(),
                provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SessionManager>>(),
                metrics: provider.GetRequiredService<ServerMetrics>()));
        services.TryAddSingleton<IAdminService, AdminService>();

        // The tick graph. The gameplay decoder is the real generated adapter (ADR-056): it resolves the
        // actor from the observer's reverse alias map and enforces the sequenced decode overload. The
        // unbound placeholder is deliberately not registered, so a host cannot silently keep rejecting
        // every command while reporting that the channel is bound.
        services.TryAddSingleton<InterestManager>(static _ => new InterestManager());
        services.TryAddSingleton<ICommandMessageDecoder, GameplayCommandMessageDecoder>();

        // The durability ports the gameplay layout needs. Nothing drains them yet: the outbox and party
        // repository wiring is the persistence worker's job, and the tick must never block on storage. They
        // are registered as singletons so a drain step can be attached without re-composing the layout.
        services.TryAddSingleton<ITradeJournal>(provider => provider.GetRequiredService<TickCharacterPersistence>());
        services.TryAddSingleton(static _ => new BoundedPartyStore());
        services.TryAddSingleton<IPartyStore>(provider => provider.GetRequiredService<BoundedPartyStore>());

        // One explicit world-scoped party registry is shared by the zones, the presence sink, and the spawn
        // producer. It is a service seam rather than a cast on the zone layout, so an alternate layout never
        // silently borrows or drops the production registry.
        services.TryAddSingleton(provider =>
            new PartyRegistry(PartyRules.Default, provider.GetRequiredService<IPartyStore>()));

        // The production gameplay layout: the full component registry, the merged W4 system graph, and one
        // factory per configured zone. It replaces the empty layout, which stays available for a host or a
        // test that deliberately simulates nothing. The concrete registration is shared so the presence seam
        // below reports to the very party registry the zones' party systems use.
        services.TryAddSingleton(provider =>
            ProductionServerZoneLayout.Create(
                provider.GetRequiredService<IOptions<ServerOptions>>().Value,
                provider.GetRequiredService<ICharacterSnapshotSink>(),
                provider.GetRequiredService<IPartyStore>(),
                provider.GetRequiredService<ITradeJournal>(),
                provider.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>(),
                provider.GetRequiredService<PartyRegistry>()));
        services.TryAddSingleton<IServerZoneLayout>(provider =>
            provider.GetRequiredService<ProductionServerZoneLayout>());

        // A released character is reported to the world-scoped party registry, or a disconnected member would
        // stay online in a registry no tick repairs.
        services.TryAddSingleton<ISessionPresenceSink>(provider =>
            new PartySessionPresence(provider.GetRequiredService<PartyRegistry>()));

        // The tick-boundary spawn queue is shared by the session actors (producer) and the tick host (drain).
        services.TryAddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
            var capacity = Math.Clamp(options.MaxSessions * 4, 64, 65_536);
            return new CharacterSpawnQueue(capacity);
        });
        services.TryAddSingleton<ICharacterSpawnRequestSink>(provider =>
            provider.GetRequiredService<CharacterSpawnQueue>());

        // The spawn producer materializes the selected character into the zone world and restores its party
        // into the same explicit world-scoped registry the presence sink and production zone systems use.
        services.TryAddSingleton<ICharacterSpawner>(provider =>
            new CharacterSpawner(
                provider.GetRequiredService<PartyRegistry>(),
                provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<CharacterSpawner>>()));

        services.TryAddSingleton<IGlobalDomainStep>(NoGlobalDomainStep.Instance);

        // The layout is the seam a host (or a test) replaces to supply its gameplay system set; an empty
        // layout is explicit, so a server that simulates no zone reports zero zones instead of inventing one.
        services.TryAddSingleton(provider =>
        {
            var loggerFactory = provider.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>();
            return new ServerTickHost(
                provider.GetRequiredService<ISessionManager>(),
                provider.GetRequiredService<IWorldRuntime>(),
                provider.GetRequiredService<IContentReadiness>(),
                provider.GetRequiredService<IServerZoneLayout>(),
                provider.GetRequiredService<InterestManager>(),
                provider.GetRequiredService<ISessionCommandSource>(),
                provider.GetRequiredService<ICommandMessageDecoder>(),
                provider.GetRequiredService<TickCharacterPersistence>(),
                provider.GetRequiredService<ISnapshotService>(),
                provider.GetRequiredService<IMonotonicClock>(),
                provider.GetRequiredService<ServerMetrics>(),
                provider.GetRequiredService<IOptions<ServerOptions>>(),
                loggerFactory,
                provider.GetRequiredService<IGlobalDomainStep>(),
                tickMetrics: provider.GetRequiredService<TickMetrics>(),
                presence: provider.GetRequiredService<ISessionPresenceSink>(),
                spawnRequests: provider.GetRequiredService<CharacterSpawnQueue>(),
                spawner: provider.GetRequiredService<ICharacterSpawner>());
        });
        services.TryAddSingleton<IServerTickHost>(provider => provider.GetRequiredService<ServerTickHost>());

        // The health reader resolves the loop through the same instance the runtime owns. The registration is
        // a Try* one so composing the server twice does not append a second entry: the runtime sums the
        // collection, and a duplicate would report every faulted tick twice.
        services.TryAddSingleton<ITickHealth>(provider => provider.GetRequiredService<ServerTickHost>());

        services.TryAddSingleton<ServerRuntime>();
        services.AddHostedService(provider => provider.GetRequiredService<ServerRuntime>());

        return services;
    }

    /// <summary>Registers an explicit content agent seam.</summary>
    /// <typeparam name="TAgent">The agent implementation.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection for chaining.</returns>
    /// <remarks>
    /// An explicit registration replaces the composed live content agent, so a host or a test can supply
    /// its own seam without duplicating the agent. The composed agent is still available as
    /// <see cref="ContentAgent"/>.
    /// </remarks>
    public static IServiceCollection AddContentAgent<TAgent>(this IServiceCollection services)
        where TAgent : class, IContentAgent
    {
        ArgumentNullException.ThrowIfNull(services);
        services.RemoveAll<IContentAgent>();
        services.TryAddSingleton<IContentAgent, TAgent>();
        return services;
    }
}
