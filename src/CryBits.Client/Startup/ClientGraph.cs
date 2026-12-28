using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Modules;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Startup;

/// <summary>Everything one running client holds apart from its window.</summary>
public sealed class ClientGraph : IAsyncDisposable
{
    private readonly ClientCompositionOptions _options;
    private readonly IClientConnectionFactory _connections;

    private ClientGraph(
        ClientCompositionOptions options,
        IClientConnectionFactory connections,
        GameFolder game,
        ClientModuleHost modules
    )
    {
        _options = options;
        _connections = connections;
        Game = game;
        Modules = modules;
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

    /// <summary>
    /// Reads the game folder and prepares a session. Nothing connects yet. The game window and the tools
    /// without one are both wired here.
    /// </summary>
    /// <param name="composition">Where the server is and how to trust it.</param>
    /// <param name="gameFolder">The compiled game.</param>
    /// <returns>The graph.</returns>
    /// <exception cref="InvalidOperationException">A module of the game cannot be loaded.</exception>
    public static ClientGraph Create(ClientCompositionOptions composition, string gameFolder)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(gameFolder);

        var cache = new ContentCache();
        var modules = LoadModules(gameFolder);
        var graph = new ClientGraph(
            composition,
            new UdpClientConnectionFactory(composition.Connection),
            GameFolder.Open(gameFolder, cache, modules.Model),
            modules
        );
        graph.Start(cache);
        return graph;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Session.DisposeAsync();

    private static ClientModuleHost LoadModules(string gameFolder)
    {
        try
        {
            return ClientModuleHost.Load(gameFolder, new BuiltInWindows());
        }
        catch (ModuleException exception)
        {
            // The client programs know nothing of the module contracts.
            throw new InvalidOperationException(exception.Message, exception);
        }
    }

    private void Start(ContentCache cache)
    {
        var events = new Events.ClientEventStream();
        Runtime = new ClientRuntime(
            new ReplicaSynchronizer(World, ZoneId.Empty, components: new ReplicaComponentReader(Modules.Model)),
            prediction: null,
            events,
            content: () => Content.Snapshot ?? Game.Snapshot
        );
        Session = new LiveClientSession(
            _connections,
            Game,
            Runtime,
            Player,
            _options,
            cache: cache,
            activeContent: Content,
            modules: Modules
        );
    }
}
