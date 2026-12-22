using CryBits.Client.Composition;
using CryBits.Client.Composition.Connection;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Client.Runtime;
using CryBits.Client.Runtime.Content;
using CryBits.Client.Runtime.Events;
using CryBits.Client.Runtime.Replication;
using CryBits.Core.Ids;
using CryBits.Presentation.Views;

namespace CryBits.Mcp;

/// <summary>One player without a window: the same session a real client runs.</summary>
public sealed class Player : IAsyncDisposable
{
    /// <summary>The password of every account these tools create.</summary>
    public const string Password = "agent-password-1";

    private ClientEventReader _events = null!;

    private Player(string name) => Name = name;

    /// <summary>The character name, also used to name the account.</summary>
    public string Name { get; }

    /// <summary>The account name.</summary>
    public string Account => "agent_" + Name.ToLowerInvariant();

    /// <summary>The live session.</summary>
    public LiveClientSession Session { get; private set; } = null!;

    /// <summary>The content the server announced.</summary>
    public ActiveContent Content { get; } = new();

    /// <summary>The ground items already announced in <see cref="Messages"/>.</summary>
    public HashSet<EntityKey> SeenDrops { get; } = [];

    /// <summary>What happened to this player, oldest first.</summary>
    public List<string> Messages { get; } = [];

    /// <summary>How many of <see cref="Messages"/> a tool already returned.</summary>
    public int Reported { get; set; }

    /// <summary>The replicated world, holding only what this player may see.</summary>
    public ReplicaWorld World => Session.Runtime.Synchronizer.World;

    /// <summary>The player's own entity, when it has arrived.</summary>
    public ReplicaEntity? Self => World.TryGet(Session.LocalPlayer.Key, out ReplicaEntity? self) ? self : null;

    /// <summary>Logs in, creating the account and character first when needed, and enters the world.</summary>
    /// <param name="name">The character name.</param>
    /// <param name="server">The server to join.</param>
    /// <param name="register">Whether the account is new.</param>
    /// <param name="cancellationToken">Cancels the join.</param>
    /// <returns>The joined player. The caller pumps it until <see cref="Self"/> arrives.</returns>
    public static async Task<Player> JoinAsync(string name, DevServer server, bool register, CancellationToken cancellationToken)
    {
        var player = new Player(name);
        var options = new ClientCompositionOptions
        {
            Connection = new ClientConnectionOptions { Port = server.Port },
        };
        var cache = new ContentCache();
        var runtime = new ClientRuntime(new ReplicaSynchronizer(new ReplicaWorld(), ZoneId.Empty), prediction: null, new ClientEventStream());
        player.Session = new LiveClientSession(
            new UdpClientConnectionFactory(options.Connection),
            GameFolder.Open(server.Folder, cache),
            runtime,
            new ClientUiLocalPlayer(),
            options,
            cache: cache,
            activeContent: player.Content);
        player._events = runtime.Events.Subscribe();

        try
        {
            if (register)
            {
                Check(await player.Session.RegisterAsync(player.Account, Password, cancellationToken).ConfigureAwait(false));
            }

            Check(await player.Session.LoginAsync(player.Account, Password, cancellationToken).ConfigureAwait(false));
            CharacterListResult list = await player.Session.ListCharactersAsync(cancellationToken).ConfigureAwait(false);
            if (list.Characters.Count == 0)
            {
                Check(await player.Session.CreateCharacterAsync(name, cancellationToken).ConfigureAwait(false));
                list = await player.Session.ListCharactersAsync(cancellationToken).ConfigureAwait(false);
            }

            Check(await player.Session.SelectCharacterAsync(list.Characters[0].Id, cancellationToken).ConfigureAwait(false));
            return player;
        }
        catch
        {
            await player.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Applies what arrived from the server.</summary>
    /// <param name="describe">Turns an event into a line, or nothing when it is not worth reading.</param>
    public void Pump(Func<Player, ClientEvent, string?> describe)
    {
        Session.Pump();
        while (_events.TryRead(out ClientEvent happened))
        {
            if (describe(this, happened) is { } line)
            {
                Messages.Add(line);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await Session.DisconnectAsync(deadline.Token).ConfigureAwait(false);
        }
        finally
        {
            await Session.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static void Check(ClientCommandResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(result.Error);
        }
    }
}
