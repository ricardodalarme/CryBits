using CryBits.Client.Composition;
using CryBits.Client.Composition.Connection;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Client.Runtime;
using CryBits.Client.Runtime.Content;
using CryBits.Client.Runtime.Replication;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;

namespace CryBits.Client.Host;

/// <summary>Everything one running client holds apart from its window.</summary>
public sealed class ClientGraph : IAsyncDisposable
{
    private readonly ClientCompositionOptions _options;
    private readonly IClientConnectionFactory _connections;
    private readonly ContentCache _cache = new();

    private ClientGraph(ClientCompositionOptions options, IClientConnectionFactory connections, GameFolder game)
    {
        _options = options;
        _connections = connections;
        Game = game;
        World = new ReplicaWorld();
        Player = new ClientUiLocalPlayer();
        Content = new ActiveContent();
    }

    /// <summary>The compiled game.</summary>
    public GameFolder Game { get; private set; }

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

    /// <summary>Reads the game folder and prepares a session. Nothing connects yet.</summary>
    /// <param name="options">The command line.</param>
    /// <returns>The graph.</returns>
    public static ClientGraph Create(LaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var composition = new ClientCompositionOptions
        {
            Connection = new ClientConnectionOptions { Host = options.Host, Port = options.Port, ZoneId = options.Zone },
        };
        var cache = new ContentCache();
        var graph = new ClientGraph(
            composition,
            new UdpClientConnectionFactory(composition.Connection),
            GameFolder.Open(options.Game, cache));
        graph.Start(cache);
        return graph;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Session.DisposeAsync();

    private void Start(ContentCache cache)
    {
        var events = new CryBits.Client.Runtime.Events.ClientEventStream();
        Runtime = new ClientRuntime(new ReplicaSynchronizer(World, ZoneId.Empty), prediction: null, events);
        Session = new LiveClientSession(_connections, Game, Runtime, Player, _options, cache: cache, activeContent: Content);
    }
}
