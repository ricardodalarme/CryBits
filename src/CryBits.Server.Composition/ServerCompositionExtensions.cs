using CryBits.Server.Admin;
using CryBits.Server.Auth;
using CryBits.Server.Characters;
using CryBits.Server.Content;
using CryBits.Server.Ingress;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;
using CryBits.Server.Snapshots;
using CryBits.Server.World;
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
/// The graph is lazy: resolving it never binds a socket, loads a certificate, or opens a database. The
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
        services.TryAddSingleton<ServerMetrics>();

        services.TryAddSingleton<IPersistenceStoreFactory>(provider =>
            EfPersistenceStoreFactory.FromOptions(
                provider.GetRequiredService<IOptions<ServerOptions>>().Value));
        services.TryAddSingleton<ICharacterPersistenceWorker>(provider =>
            new EfCharacterPersistenceWorker(
                provider.GetRequiredService<IOptions<ServerOptions>>().Value,
                provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<ICharacterSessionPersistence>(provider =>
            new CharacterSessionPersistence(
                provider.GetRequiredService<ICharacterPersistenceWorker>(),
                provider.GetRequiredService<TimeProvider>()));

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
            new QuicServerTransportFactory(
                provider.GetRequiredService<IOptions<ServerOptions>>().Value.Quic));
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

        // The gameplay command decoder is a W5-H artifact. Until the schema declares command messages the
        // only decoder is the explicit unbound one; registering it here keeps the seam resolvable and makes
        // the runtime report that commands are unavailable instead of failing to compose.
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ICommandMessageDecoder>(UnboundCommandMessageDecoder.Instance));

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
