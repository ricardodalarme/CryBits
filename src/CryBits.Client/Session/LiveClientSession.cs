using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Login;
using CryBits.Client.Modules;
using CryBits.Client.Startup;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Versioning;

namespace CryBits.Client.Session;

/// <summary>
/// A client protocol failure the host reports at startup instead of retrying forever.
/// </summary>
/// <remarks>The message is player-safe and never contains a credential, a token, or a password.</remarks>
public sealed class ClientProtocolException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="detail">The player-safe detail.</param>
    /// <param name="inner">The underlying failure, when any.</param>
    public ClientProtocolException(string detail, Exception? inner = null)
        : base(detail, inner)
    {
    }
}

/// <summary>
/// The startup and steady-state client protocol flow.
/// </summary>
/// <remarks>
/// <para>
/// This is the one object the host drives. It composes the parts of a session around the
/// <see cref="ClientSession"/> state machine and drives the steps that touch all of them: draining the
/// received frames, reconnecting and tearing down.
/// </para>
/// <para>
/// The handshake is request/response and runs on the caller's thread before the shell shows the game. After
/// <c>ZoneReady</c> the receive loop only enqueues immutable frames; <see cref="Pump"/> drains them on the
/// client loop thread and applies snapshots to the replica. No network callback mutates the replica, so the
/// event stream stays single-threaded (ADR-044).
/// </para>
/// </remarks>
public sealed class LiveClientSession : IAsyncDisposable
{
    private readonly MoveInputHistory _moves = new();

    private readonly ClientRuntime _runtime;
    private readonly ClientSession _session;
    private readonly ClientUiLocalPlayer _localPlayer;

    /// <summary>Creates the session.</summary>
    /// <param name="connections">The connection factory.</param>
    /// <param name="content">The content snapshot loader.</param>
    /// <param name="runtime">The client runtime façade.</param>
    /// <param name="localPlayer">The local player hand-off object.</param>
    /// <param name="options">The composition options.</param>
    /// <param name="clock">A monotonic millisecond clock, or <see langword="null"/> for the default.</param>
    /// <param name="cache">The in-memory content cache to stage and activate, or <see langword="null"/> for one.</param>
    /// <param name="activeContent">The active content catalog the UI reads, or <see langword="null"/> for one.</param>
    /// <param name="modules">The game's loaded modules, or <see langword="null"/> when none were loaded.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public LiveClientSession(
        IClientConnectionFactory connections,
        IContentSnapshotLoader content,
        ClientRuntime runtime,
        ClientUiLocalPlayer localPlayer,
        ClientCompositionOptions options,
        Func<long>? clock = null,
        ContentCache? cache = null,
        ActiveContent? activeContent = null,
        ClientModuleHost? modules = null)
    {
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(options);
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _localPlayer = localPlayer ?? throw new ArgumentNullException(nameof(localPlayer));
        cache ??= new ContentCache();
        activeContent ??= new ActiveContent();
        // Without a game's modules the engine's own commands, such as map notes, still have to be sent.
        modules ??= new ClientModuleHost(
            new GameBuilder().Add<RpgShared>().AddClient(new Screens.BuiltInWindows()).Build());

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        clock ??= () => stopwatch.ElapsedMilliseconds;
        _session = new ClientSession();
        ContentHash contractHash = NetworkContract.HashFor(modules.Model);
        IClientLogin? login = connections is IClientLoginFactory loginFactory && !options.Connection.TrustedLoopback
            ? loginFactory.CreateLogin(contractHash, options.Connection.ClientVersion)
            : null;

        Decoder = new ClientFrameDecoder();
        Link = new ClientLink(connections, options, modules, contractHash, _session, Decoder, clock);
        Replication = new ClientReplication(Link, _session, _runtime, Decoder, _moves);
        Messages = new ClientControlReader(_runtime, _localPlayer, activeContent, modules, Decoder, Replication);
        Commands = new ClientCommands(Link, _session, _runtime, _localPlayer, modules, _moves);
        Characters = new ClientCharacters(
            Link, _session, _runtime, _localPlayer, options, content, cache, activeContent, Replication);
        Accounts = new ClientAccounts(
            Link, _session, options, login, connections, contractHash, modules, Characters, DisconnectAsync);
    }

    /// <summary>The session state machine.</summary>
    public ClientSession Session => _session;

    /// <summary>The client runtime the screen binds to.</summary>
    public ClientRuntime Runtime => _runtime;

    /// <summary>The local player identity the UI reads.</summary>
    public ClientUiLocalPlayer LocalPlayer => _localPlayer;

    /// <summary>Returns whether the session is live.</summary>
    public bool IsActive => _session.IsActive;

    /// <summary>The connection to the server and its clock.</summary>
    public ClientLink Link { get; }

    /// <summary>Signing in and account settings.</summary>
    public ClientAccounts Accounts { get; }

    /// <summary>Characters and entering the game.</summary>
    public ClientCharacters Characters { get; }

    /// <summary>The requests of the local player.</summary>
    public ClientCommands Commands { get; }

    /// <summary>Received frames and snapshots.</summary>
    public ClientReplication Replication { get; }

    /// <summary>The server's messages, as client events.</summary>
    public ClientControlReader Messages { get; }

    /// <summary>The frames that could not be decoded.</summary>
    public ClientFrameDecoder Decoder { get; }

    /// <summary>Drops the connection and connects again.</summary>
    public async Task<ClientCommandResult> ReconnectAsync(CancellationToken cancellationToken = default)
    {
        await DisconnectAsync(cancellationToken).ConfigureAwait(false);

        _session.Reset();
        Link.Handshake = null;
        _runtime.Reset(new Position(default, default, Direction.Down));
        _runtime.Synchronizer.Reset();
        Characters.Forget();
        Replication.ForgetZone();

        if (Accounts.UsesLoginEndpoint)
        {
            return await Accounts.SignInAgainAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await Link.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <summary>Signs out and drops the connection.</summary>
    public async Task<ClientCommandResult> DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (_session.State == ClientSessionState.Active)
        {
            _session.Fire(ClientSessionEvent.Disconnect, Link.Now);
        }

        await Replication.StopAsync().ConfigureAwait(false);
        await Link.CloseAsync(cancellationToken).ConfigureAwait(false);

        if (_session.State == ClientSessionState.Draining)
        {
            _session.Fire(ClientSessionEvent.Drained, Link.Now);
        }

        _session.Reset();
        Messages.ForgetError();
        _moves.Clear();
        return ClientCommandResult.Ok();
    }

    /// <summary>Drains the frames received since the last pump and applies them.</summary>
    /// <returns>The number of frames applied.</returns>
    /// <remarks>
    /// Snapshots are applied only while the session may apply them. A control event is decoded through the
    /// generated registry and published to the single event stream; an unknown event is counted as a decode
    /// failure rather than closing the session, so a newer server fact cannot take the client down.
    /// </remarks>
    public int Pump()
    {
        var applied = 0;

        if (Replication.TakeSnapshot() is { } pending)
        {
            Replication.ApplySnapshot(pending.Payload);
            applied++;
        }

        while (Replication.TryDequeue(out ClientInboundFrame frame))
        {
            applied++;
            Messages.Apply(frame);
        }

        return applied;
    }

    /// <summary>Forgets every derived table and returns to a disconnected state.</summary>
    public void Reset()
    {
        _runtime.Reset(new Position(default, default, Direction.Down));
        _runtime.SetLocalPlayer(EntityKey.Empty);
        _session.Reset();
        Link.Handshake = null;
        Characters.Forget();
        Replication.ForgetZone();
        _localPlayer.Key = default;
        _moves.Clear();
        Replication.DiscardQueued();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Accounts.Forget();
        if (Link.Connection is not null)
        {
            await DisconnectAsync().ConfigureAwait(false);
        }

        await Replication.StopAsync().ConfigureAwait(false);
        Link.Connection = null;
        Replication.Dispose();
    }
}
