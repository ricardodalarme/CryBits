using CryBits.Client.Composition.Assets;
using CryBits.Client.Composition.Audio;
using CryBits.Client.Composition.Connection;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Client.Composition.Shell;
using CryBits.Client.Composition.Ticker;
using CryBits.Client.Composition.Viewport;
using CryBits.Client.Runtime;
using CryBits.Client.Runtime.Connection;
using CryBits.Client.Runtime.Content;
using CryBits.Client.Runtime.Events;
using CryBits.Client.Runtime.Replication;
using CryBits.Client.UI.Adapters;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Ports;
using CryBits.Client.UI.Views.Controls;
using CryBits.Content.Client;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Input;
using CryBits.Presentation.Views;
using CryBits.Rendering.Assets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CryBits.Client.Composition;

/// <summary>
/// The composition root of the CryBits client.
/// </summary>
/// <remarks>
/// <para>
/// This is the only place the client layers are connected. It composes the Avalonia shell, the client
/// runtime, the QUIC connection, the content cache and revision service, the renderer viewport seam, the
/// audio owner, the input router, and the typed session ports. It never references the server, the
/// simulation, or persistence; the offline host is the one project that composes both sides.
/// </para>
/// <para>
/// The graph is lazy: resolving a service never binds a socket, opens an audio device, or loads a
/// certificate. The transport connects, the audio engine is constructed, and the content revision is loaded
/// when the host's startup sequence asks for it.
/// </para>
/// </remarks>
public static class ClientCompositionExtensions
{
    /// <summary>Registers the client graph over the <c>Client</c> configuration section.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration root.</param>
    /// <returns>The same collection, for chaining.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static IServiceCollection AddCryBitsClient(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        ClientCompositionOptions options =
            configuration.GetSection(ClientCompositionOptions.SectionName).Get<ClientCompositionOptions>()
            ?? new ClientCompositionOptions();

        services.AddSingleton(options);
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<ClientCompositionOptions>, ClientCompositionOptionsValidator>());

        // The shell registrations are the defaults; the live ports replace the placeholders below. Screens
        // never ask which implementation they received.
        services.AddClientUi(
            new ClientUiOptions
            {
                ApplicationName = options.Shell.ApplicationName,
                ChatHistoryLimit = options.Shell.ChatHistoryLimit,
            });

        services.AddSingleton(new ClientUiLocalPlayer());
        services.AddSingleton<ActiveContent>();
        services.AddSingleton(provider =>
            new ContentCache(new ContentCacheOptions { ByteBudget = options.Content.ByteBudget }));
        services.AddSingleton(provider =>
            new ContentFileStore(options.Content.CacheDirectory));

        services.AddSingleton<ReplicaWorld>();
        services.AddSingleton<ClientEventStream>();
        services.AddSingleton(provider => new ReplicaSynchronizer(
            provider.GetRequiredService<ReplicaWorld>(),
            ZoneId.Empty));
        services.AddSingleton(provider => new ClientRuntime(
            provider.GetRequiredService<ReplicaSynchronizer>(),
            prediction: null,
            provider.GetRequiredService<ClientEventStream>()));

        services.RemoveAll<IClientUiReplicaSource>();
        services.AddSingleton<IClientUiReplicaSource>(provider => new ReplicaWorldSource(
            provider.GetRequiredService<ReplicaWorld>(),
            provider.GetRequiredService<ClientUiLocalPlayer>()));

        services.RemoveAll<IItemLabelResolver>();
        services.AddSingleton<IItemLabelResolver, ContentItemLabelResolver>();

        services.RemoveAll<IClientUiEventSource>();
        services.AddSingleton<IClientUiEventSource>(provider => new ClientUiEventAdapter(
            provider.GetRequiredService<ClientEventStream>(),
            provider.GetRequiredService<IClientUiReplicaSource>(),
            provider.GetRequiredService<IItemLabelResolver>(),
            provider.GetRequiredService<ClientUiOptions>()));

        services.AddSingleton<ContentAssetImageSource>();
        services.RemoveAll<IAssetImageSource>();
        services.AddSingleton<IAssetImageSource>(provider => provider.GetRequiredService<ContentAssetImageSource>());
        services.AddSingleton<ContentFontAtlasSource>();
        services.AddSingleton<IFontAtlas>(provider => provider.GetRequiredService<ContentFontAtlasSource>());

        services.AddSingleton<IClientThreadDispatcher>(InlineClientThreadDispatcher.Instance);
        services.AddSingleton<IUiThreadDispatcher>(AvaloniaUiThreadDispatcher.Instance);
        services.AddSingleton(provider => new AudioHost(
            options.Audio.Enabled ? new MonoGameAudioBackendFactory(options.Audio) : null,
            provider.GetRequiredService<IClientThreadDispatcher>(),
            options.Audio));

        services.RemoveAll<IGameFrameTicker>();
        services.AddSingleton<IGameFrameTicker>(provider => new UiThreadGameFrameTicker(
            provider.GetRequiredService<IUiThreadDispatcher>()));

        services.RemoveAll<IGameViewportHost>();
        services.AddSingleton<IGameViewportHost>(static _ => new RendererGameViewportHost());

        services.AddSingleton<IClientShell, DeferredClientShell>();

        if (!options.Offline)
        {
            services.AddSingleton(provider => new ContentServiceClient(
                new ContentClientOptions
                {
                    Address = ResolveAddress(options.Content),
                    Token = ResolveToken(options.Content),
                }));
            services.AddSingleton<IContentAssetFetcher, ContentServiceAssetFetcher>();
            services.AddSingleton<IContentSnapshotLoader>(provider => new ContentServiceSnapshotLoader(
                provider.GetRequiredService<ContentServiceClient>(),
                provider.GetRequiredService<ContentCache>(),
                provider.GetRequiredService<ContentFileStore>(),
                ResolveSchemaHash(options.Content)));
            services.AddSingleton<IClientConnectionFactory>(_ => new QuicClientConnectionFactory(options.Connection));
        }
        else
        {
            // The offline host supplies the loopback factory and the local snapshot loader after this call.
            // A container that resolves the session without those overrides fails loudly instead of dialling.
            services.AddSingleton<IContentSnapshotLoader>(_ => new LocalContentSnapshotLoader(
                options.Content.OfflineBundlePath,
                ResolveSchemaHash(options.Content),
                allowEmpty: true));
        }

        services.AddSingleton(provider => new ContentRevisionService(
            provider.GetRequiredService<ContentCache>(),
            provider.GetRequiredService<ContentFileStore>(),
            provider.GetService<IContentAssetFetcher>()));

        services.AddSingleton(provider => new LiveClientSession(
            provider.GetRequiredService<IClientConnectionFactory>(),
            provider.GetRequiredService<IContentSnapshotLoader>(),
            provider.GetRequiredService<ClientRuntime>(),
            provider.GetRequiredService<ClientUiLocalPlayer>(),
            provider.GetRequiredService<ClientCompositionOptions>(),
            cache: provider.GetRequiredService<ContentCache>(),
            activeContent: provider.GetRequiredService<ActiveContent>()));

        services.RemoveAll<IClientSessionCommands>();
        services.AddSingleton<IClientSessionCommands>(provider => provider.GetRequiredService<LiveClientSession>());

        return services;
    }

    /// <summary>Replaces the offline connection factory with one over a loopback network.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="network">The loopback network the embedded server listens on.</param>
    /// <param name="address">The listener address.</param>
    /// <returns>The same collection, for chaining.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static IServiceCollection AddCryBitsOfflineTransport(
        this IServiceCollection services,
        CryBits.Net.Loopback.LoopbackNetwork network,
        CryBits.Net.Abstractions.TransportAddress address)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(network);

        services.RemoveAll<IClientConnectionFactory>();
        services.AddSingleton<IClientConnectionFactory>(_ => new LoopbackClientConnectionFactory(network, address));
        return services;
    }

    private static string ResolveAddress(ClientContentOptions content) => content.Address;

    private static string? ResolveToken(ClientContentOptions content)
    {
        if (string.IsNullOrWhiteSpace(content.TokenFile))
        {
            return string.IsNullOrWhiteSpace(content.Token) ? null : content.Token;
        }

        // A mounted secret beats an inline value: the file is the deployment's trust boundary.
        return File.ReadAllText(content.TokenFile).Trim();
    }

    private static ContentHash ResolveSchemaHash(ClientContentOptions content) =>
        string.IsNullOrWhiteSpace(content.SchemaHash)
            ? CryBits.Content.Catalogs.ContentSchemaIdentity.Compute(
                CryBits.Content.Catalogs.ContentSchemaVersion.Current)
            : ContentHash.Parse(content.SchemaHash);
}
