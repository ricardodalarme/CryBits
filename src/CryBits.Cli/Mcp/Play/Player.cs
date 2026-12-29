using System.Collections.ObjectModel;
using CryBits.Client.Bank;
using CryBits.Client.Commands;
using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Crafting;
using CryBits.Client.Dialogues;
using CryBits.Client.Events;
using CryBits.Client.Login;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Shops;
using CryBits.Client.Startup;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Core.Ids;

namespace CryBits.Cli.Mcp.Play;

/// <summary>One player without a window: the same session a real client runs.</summary>
public sealed class Player : IAsyncDisposable
{
    /// <summary>The password of every account these tools create.</summary>
    public const string Password = "agent-password-1";

    private ClientEventReader _events = null!;

    private Player(string name)
    {
        Name = name;
    }

    /// <summary>The character name, also used to name the account.</summary>
    public string Name { get; }

    /// <summary>The account name.</summary>
    public string Account { get; private init; } = string.Empty;

    /// <summary>The live session.</summary>
    public ServerConnection Session { get; private set; } = null!;

    /// <summary>The headless client screen model: the dialogue, shop and quest views of this player.</summary>
    public ScreenList Screens { get; private set; } = null!;

    /// <summary>The content the server announced.</summary>
    public ActiveContent Content { get; private set; } = null!;

    /// <summary>The ground items already announced in <see cref="Messages"/>.</summary>
    public HashSet<EntityKey> SeenDrops { get; } = [];

    /// <summary>What happened to this player, oldest first.</summary>
    public Collection<string> Messages { get; } = [];

    /// <summary>How many of <see cref="Messages"/> a tool already returned.</summary>
    public int Reported { get; set; }

    /// <summary>The definition of the open conversation, or empty for a single line or no dialogue.</summary>
    public ContentId<DialogueDefinition> DialogueId { get; private set; }

    /// <summary>The node index of the open conversation, or zero.</summary>
    public int DialogueNode { get; private set; }

    /// <summary>A counter that changes whenever a dialogue or shop event arrives for this player.</summary>
    public int InteractionChanges { get; private set; }

    /// <summary>How many commands the server rejected for this player.</summary>
    public int Rejections { get; private set; }

    /// <summary>How many times this player has died since joining, even when the respawn is already back.</summary>
    public int Deaths { get; private set; }

    /// <summary>The replicated world, holding only what this player may see.</summary>
    public ReplicaWorld World => Session.Runtime.Synchronizer.World;

    /// <summary>The player's own entity, when it has arrived.</summary>
    public ReplicaEntity? Self => World.TryGet(Session.LocalPlayer.Key, out var self) ? self : null;

    /// <summary>Logs in, creating the account and character first when needed, and enters the world.</summary>
    /// <param name="name">The character name.</param>
    /// <param name="server">The server to join.</param>
    /// <param name="register">Whether the account is new.</param>
    /// <param name="cancellationToken">Cancels the join.</param>
    /// <returns>The joined player. The caller pumps it until <see cref="Self"/> arrives.</returns>
    public static Task<Player> JoinAsync(
        string name,
        DevServer server,
        bool register,
        CancellationToken cancellationToken
    ) =>
        JoinAsync(
            name,
            "agent_" + name.ToLowerInvariant(),
            server.Port,
            server.Folder,
            register,
            cancellationToken,
            server.LoginPort,
            server.Fingerprint
        );

    /// <summary>Logs an account in to a server on this computer and enters with one of its characters.</summary>
    /// <param name="name">The character name.</param>
    /// <param name="account">The account name.</param>
    /// <param name="port">The server's port.</param>
    /// <param name="folder">The compiled game the server runs.</param>
    /// <param name="register">Whether the account is new.</param>
    /// <param name="cancellationToken">Cancels the join.</param>
    /// <param name="loginPort">The TLS login TCP port, or <see langword="null"/> for the default.</param>
    /// <param name="pin">The pinned server certificate SHA-256 fingerprint, or <see langword="null"/> for local default trust.</param>
    /// <returns>The joined player.</returns>
    public static async Task<Player> JoinAsync(
        string name,
        string account,
        int port,
        string folder,
        bool register,
        CancellationToken cancellationToken,
        int? loginPort = null,
        string? pin = null
    )
    {
        var player = new Player(name) { Account = account };
        var options = new ClientCompositionOptions
        {
            Connection = new ClientConnectionOptions
            {
                Host = "127.0.0.1",
                Port = port,
                LoginHost = "127.0.0.1",
                LoginPort = loginPort ?? 7778,
                TrustMode = string.IsNullOrEmpty(pin) ? null : LoginTrustMode.Pinned,
                Pin = pin ?? string.Empty,
            },
        };
        var client = ClientGraph.Create(options, folder);
        player.Content = client.Content;
        player.Session = client.Session;
        player.Screens = new ScreenList(client.Session, client.Runtime, client.World, client.Player, () =>
            client.Content.Snapshot ?? client.Game.Snapshot
        );
        player._events = client.Runtime.Events.Subscribe();

        try
        {
            if (register)
            {
                Check(
                    await player
                        .Session.Accounts.RegisterAsync(player.Account, Password, cancellationToken)
                        .ConfigureAwait(false)
                );
            }

            Check(
                await player
                    .Session.Accounts.LoginAsync(player.Account, Password, cancellationToken)
                    .ConfigureAwait(false)
            );
            var list = await player.Session.Characters.ListCharactersAsync(cancellationToken).ConfigureAwait(false);
            if (list.Characters.Count == 0)
            {
                Check(
                    await player.Session.Characters.CreateCharacterAsync(name, cancellationToken).ConfigureAwait(false)
                );
                list = await player.Session.Characters.ListCharactersAsync(cancellationToken).ConfigureAwait(false);
            }

            Check(
                await player
                    .Session.Characters.SelectCharacterAsync(
                        (list.Characters.FirstOrDefault(c => c.Name == name) ?? list.Characters[0]).Id,
                        cancellationToken
                    )
                    .ConfigureAwait(false)
            );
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
        Screens.Update();
        while (_events.TryRead(out var happened))
        {
            Track(happened);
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

    private void Track(in ClientEvent happened)
    {
        if (happened is ReplicaResetRaised)
        {
            DialogueId = default;
            DialogueNode = 0;
            return;
        }

        if (happened.Subject != Session.LocalPlayer.Key)
        {
            return;
        }

        switch (happened)
        {
            case DialogueShownRaised shown:
                DialogueId = shown.DialogueId;
                DialogueNode = shown.Node;
                InteractionChanges++;
                break;
            case DialogueClosedRaised:
                DialogueId = default;
                DialogueNode = 0;
                InteractionChanges++;
                break;
            case ShopOpenedRaised:
            case ShopClosedRaised:
            case CraftingOpenedRaised:
            case BankShownRaised:
                InteractionChanges++;
                break;
            case CommandRejectedRaised:
                Rejections++;
                break;
            case EntityDiedRaised:
                Deaths++;
                break;
        }
    }
}
