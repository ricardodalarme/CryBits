using CryBits.Client;
using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Login;
using CryBits.Client.Modules;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.SinglePlayer;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Startup;

/// <summary>Everything one running client holds apart from its window.</summary>
public sealed class ClientGraph : IAsyncDisposable
{
    private readonly ClientCompositionOptions _options;
    private readonly IClientConnectionFactory _connections;
    private readonly ContentCache _cache = new();
    private readonly LocalServer? _localServer;

    private ClientGraph(
        ClientCompositionOptions options,
        IClientConnectionFactory connections,
        GameFolder game,
        ClientModuleHost modules,
        LocalServer? localServer)
    {
        _options = options;
        _connections = connections;
        Game = game;
        Modules = modules;
        _localServer = localServer;
        World = new ReplicaWorld();
        Player = new ClientUiLocalPlayer();
        Content = new ActiveContent();
    }

    /// <summary>The compiled game.</summary>
    public GameFolder Game { get; private set; }

    /// <summary>The frozen module parts the game loaded.</summary>
    public ClientModuleHost Modules { get; }

    /// <summary>The replicated world.</summary>
    public ReplicaWorld World { get; }

    /// <summary>The local player.</summary>
    public ClientUiLocalPlayer Player { get; }

    /// <summary>The content the server announced.</summary>
    public ActiveContent Content { get; }

    /// <summary>The client runtime.</summary>
    public ClientRuntime Runtime { get; private set; } = null!;

    /// <summary>The live session.</summary>
    public LiveClientSession Session { get; private set; } = null!;

    /// <summary>The single-player server this client started, if any.</summary>
    public LocalServer? LocalServer => _localServer;

    /// <summary>Reads the game folder and prepares a session. Nothing connects yet.</summary>
    /// <param name="options">The command line.</param>
    /// <param name="cancellationToken">Cancels starting a single-player server.</param>
    /// <returns>The graph.</returns>
    public static ClientGraph Create(LaunchOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var composition = new ClientCompositionOptions
        {
            Connection = new ClientConnectionOptions
            {
                Host = options.Host,
                Port = options.Port,
                ZoneId = options.Zone,
                LoginPort = options.LoginPort,
                Pin = options.Pin ?? string.Empty,
                TrustMode = options.CertificateAuthority ? LoginTrustMode.Ca : null,
                PinStorePath = options.PinStore ?? LaunchOptions.DefaultPinStore,
            },
        };
        var cache = new ContentCache();
        var modules = ClientModuleHost.Load(options.Game);
        var gameFolder = GameFolder.Open(options.Game, cache, modules.Model);
        LocalServer? local = null;
        if (options.SinglePlayer)
        {
            local = LocalServer.Start(options, cancellationToken);
            composition = composition with
            {
                Connection = composition.Connection with { Host = "127.0.0.1", Port = local.Port, TrustedLoopback = true },
            };
        }

        var graph = new ClientGraph(
            composition,
            new UdpClientConnectionFactory(composition.Connection),
            gameFolder,
            modules,
            local);
        graph.Start(cache);
        return graph;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Session.DisposeAsync().ConfigureAwait(false);
        if (_localServer is not null)
        {
            await _localServer.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void Start(ContentCache cache)
    {
        var events = new CryBits.Client.Events.ClientEventStream();
        Runtime = new ClientRuntime(
            new ReplicaSynchronizer(World, ZoneId.Empty, components: new ReplicaComponentBodyReader(Modules.Model)),
            prediction: null,
            events,
            content: () => Content.Snapshot ?? Game.Snapshot);
        Session = new LiveClientSession(
            _connections,
            Game,
            Runtime,
            Player,
            _options,
            cache: cache,
            activeContent: Content,
            modules: Modules);
    }
}
