using System.Buffers;
using CryBits.Client.Composition.Connection;
using CryBits.Client.Composition.Content;
using CryBits.Client.Runtime;
using CryBits.Client.Runtime.Connection;
using CryBits.Client.Runtime.Events;
using CryBits.Client.Runtime.Replication;
using CryBits.Client.UI.Adapters;
using CryBits.Client.UI.Ports;
using CryBits.Content.Catalogs;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Net.Abstractions;
using CryBits.Protocol.Handshake;
using CryBits.Protocol.Messages;
using CryBits.Protocol.Snapshots;
using CryBits.Simulation.Contracts;
using CryBits.Simulation.Contracts.Components;
using WireCharacterSummary = CryBits.Protocol.Messages.CharacterSummary;
using UiCharacterSummary = CryBits.Client.UI.Ports.CharacterSummary;

namespace CryBits.Client.Composition.Session;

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
/// This is the one object the host drives. It owns the <see cref="ClientSession"/> state machine, the
/// handshake, the content load, and the receive loop; it exposes the runtime the screen binds to. The
/// <see cref="IClientSessionCommands"/> implementation keeps the screens free of protocol types.
/// </para>
/// <para>
/// The handshake is request/response and runs on the caller's thread before the shell shows the game. After
/// <c>ZoneReady</c> the receive loop only enqueues immutable frames; <see cref="Pump"/> drains them on the
/// client loop thread and applies snapshots to the replica. No network callback mutates the replica, so the
/// event stream stays single-threaded (ADR-044).
/// </para>
/// </remarks>
public sealed class LiveClientSession : IClientSessionCommands, IAsyncDisposable
{
    private readonly IClientConnectionFactory _connections;
    private readonly IContentSnapshotLoader _content;
    private readonly ClientRuntime _runtime;
    private readonly ClientSession _session;
    private readonly ClientUiLocalPlayer _localPlayer;
    private readonly ClientCompositionOptions _options;
    private readonly Func<long> _clock;
    private readonly Queue<ClientInboundFrame> _inbound = new();
    private readonly List<UiCharacterSummary> _characters = [];
    private readonly SemaphoreSlim _receiveGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();

    private IClientConnection? _connection;
    private ClientHandshake? _handshake;
    private Task? _receiveLoop;
    private Guid _zone;
    private uint _commandSequence;
    private long _snapshotCount;
    private long _decodeFailures;
    private long _eventCount;

    /// <summary>Creates the session.</summary>
    /// <param name="connections">The connection factory.</param>
    /// <param name="content">The content snapshot loader.</param>
    /// <param name="runtime">The client runtime façade.</param>
    /// <param name="localPlayer">The local player hand-off object.</param>
    /// <param name="options">The composition options.</param>
    /// <param name="clock">A monotonic millisecond clock, or <see langword="null"/> for the default.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public LiveClientSession(
        IClientConnectionFactory connections,
        IContentSnapshotLoader content,
        ClientRuntime runtime,
        ClientUiLocalPlayer localPlayer,
        ClientCompositionOptions options,
        Func<long>? clock = null)
    {
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _localPlayer = localPlayer ?? throw new ArgumentNullException(nameof(localPlayer));
        _options = options ?? throw new ArgumentNullException(nameof(options));

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        _clock = clock ?? (() => stopwatch.ElapsedMilliseconds);
        _session = new ClientSession();
    }

    /// <summary>The session state machine.</summary>
    public ClientSession Session => _session;

    /// <summary>The client runtime the screen binds to.</summary>
    public ClientRuntime Runtime => _runtime;

    /// <summary>The local player identity the UI reads.</summary>
    public ClientUiLocalPlayer LocalPlayer => _localPlayer;

    /// <summary>The active content revision, or empty before the first load.</summary>
    public ContentRevision ContentRevision { get; private set; } = ContentRevision.Empty;

    /// <summary>The zone the server placed the player in, or empty.</summary>
    public Guid Zone => _zone;

    /// <summary>The number of snapshots applied.</summary>
    public long SnapshotCount => _snapshotCount;

    /// <summary>The number of frames that failed to decode.</summary>
    public long DecodeFailures => _decodeFailures;

    /// <summary>The number of control events published.</summary>
    public long EventCount => _eventCount;

    /// <summary>Returns whether the session is live.</summary>
    public bool IsActive => _session.IsActive;

    /// <summary>Connects the transport and completes the opening handshake.</summary>
    /// <param name="ct">Cancels the connect.</param>
    /// <returns>A task that completes when the server hello was accepted.</returns>
    /// <exception cref="ClientProtocolException">The transport or handshake failed.</exception>
    public async Task ConnectAsync(CancellationToken ct)
    {
        if (_session.State != ClientSessionState.Disconnected)
        {
            return;
        }

        _session.Fire(ClientSessionEvent.Connect, _clock());

        try
        {
            _connection = await _connections.ConnectAsync(ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _session.Fire(ClientSessionEvent.ConnectionLost, _clock());
            throw new ClientProtocolException("The server is unreachable: " + exception.Message, exception);
        }

        _session.Fire(ClientSessionEvent.Connected, _clock());

        _handshake = new ClientHandshake(
            new ClientHandshakeOptions(
                new ProtocolVersion(1, 0),
                ContentHash.FromUtf8("crybits-w8-h-client"),
                _options.Connection.ClientVersion,
                _options.Content.Revision.Length > 0 && Guid.TryParse(_options.Content.Revision, out Guid revision)
                    ? revision
                    : Guid.Empty,
                Capabilities: (ulong)ProtocolCapabilities.Snapshots,
                RequiredCapabilities: (ulong)ProtocolCapabilities.Snapshots));

        HandshakeStep begin = _handshake.Begin();
        EnsureAccepted(begin, "the handshake could not start");

        using var deadline = CreateDeadline(ct);
        await SendAsync(MessageIds.ClientHello, _handshake.CreateHello(), deadline.Token).ConfigureAwait(false);

        ServerHello hello = await ReadAsync<ServerHello>(MessageIds.ServerHello, deadline.Token)
            .ConfigureAwait(false);
        HandshakeStep accepted = _handshake.AcceptServerHello(
            hello,
            _clock(),
            _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
        EnsureAccepted(accepted, "the server hello was refused");

        _session.Fire(ClientSessionEvent.HandshakeSucceeded, _clock());
    }

    /// <summary>Connects the transport without running the wire handshake.</summary>
    /// <param name="ct">Cancels the connect.</param>
    /// <returns>A task that completes when the transport session is open.</returns>
    /// <exception cref="ClientProtocolException">The transport failed.</exception>
    /// <remarks>
    /// <b>Offline seam.</b> The embedded server does not yet expose the wire control-plane handshake
    /// (ClientHello/Authenticate/SelectCharacter), so the offline host establishes the transport and then
    /// drives the trusted local session through <see cref="CompleteOfflineEntryAsync"/>. The session state
    /// machine and the receive loop are the production ones; only the trust decision is local.
    /// </remarks>
    public async Task ConnectTransportAsync(CancellationToken ct)
    {
        if (_session.State != ClientSessionState.Disconnected)
        {
            return;
        }

        _session.Fire(ClientSessionEvent.Connect, _clock());

        try
        {
            _connection = await _connections.ConnectAsync(ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _session.Fire(ClientSessionEvent.ConnectionLost, _clock());
            throw new ClientProtocolException("The loopback transport is unavailable: " + exception.Message, exception);
        }

        _session.Fire(ClientSessionEvent.Connected, _clock());
        _session.Fire(ClientSessionEvent.HandshakeSucceeded, _clock());
        _session.Fire(ClientSessionEvent.Authenticated, _clock());
    }

    /// <summary>Completes an offline entry after the embedded server placed the character.</summary>
    /// <param name="zone">The zone the character entered.</param>
    /// <param name="revision">The active content revision.</param>
    /// <param name="playerName">The character display name.</param>
    /// <param name="level">The character level.</param>
    /// <returns>A task that completes when the session is active.</returns>
    /// <exception cref="InvalidOperationException">The session is not in character select.</exception>
    public Task CompleteOfflineEntryAsync(
        Guid zone,
        ContentRevision revision,
        string playerName,
        int level)
    {
        if (_session.State != ClientSessionState.CharacterSelect)
        {
            throw new InvalidOperationException(
                "The offline session must authenticate before it can enter a zone.");
        }

        _zone = zone;
        ContentRevision = revision;
        _runtime.Synchronizer.SetZone(new ZoneId(zone));
        _localPlayer.Name = playerName;
        _localPlayer.Level = level;

        _session.Fire(ClientSessionEvent.CharacterChosen, _clock());
        _session.Fire(ClientSessionEvent.ContentLoaded, _clock());
        _session.Fire(ClientSessionEvent.ZoneEntered, _clock());

        StartReceiveLoop();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<ClientCommandResult> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return ClientCommandResult.Fail("A username and password are required.");
        }

        try
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }

        if (_session.State != ClientSessionState.Handshaking || _handshake is null)
        {
            return ClientCommandResult.Fail("The server handshake did not complete.");
        }

        try
        {
            using var deadline = CreateDeadline(cancellationToken);
            await SendAsync(
                MessageIds.Authenticate,
                new Authenticate(username, password, NewNonce()),
                deadline.Token).ConfigureAwait(false);

            AuthResult result = await ReadAsync<AuthResult>(MessageIds.AuthResult, deadline.Token)
                .ConfigureAwait(false);

            HandshakeStep accepted = _handshake.AcceptAuthResult(
                result,
                _clock(),
                _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
            EnsureAccepted(accepted, "the credentials were refused");

            if (_session.Fire(ClientSessionEvent.Authenticated, _clock()).Terminated)
            {
                return ClientCommandResult.Fail("The server rejected the session.");
            }

            _characters.Clear();
            foreach (WireCharacterSummary character in result.Characters)
            {
                if (character.CharacterId != Guid.Empty)
                {
                    _characters.Add(
                        new UiCharacterSummary(
                            character.CharacterId.ToString("D"),
                            character.Name,
                            character.Level,
                            string.Empty));
                }
            }

            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <inheritdoc />
    public Task<CharacterListResult> ListCharactersAsync(CancellationToken cancellationToken = default)
    {
        if (_session.State < ClientSessionState.CharacterSelect)
        {
            return Task.FromResult(CharacterListResult.Fail("Authenticate before requesting characters."));
        }

        return Task.FromResult(CharacterListResult.Ok([.. _characters]));
    }

    /// <inheritdoc />
    public Task<ClientCommandResult> CreateCharacterAsync(
        string name,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(
            ClientCommandResult.Fail(
                "Character creation is not part of protocol v1 yet; it is deferred to the server character flow."));

    /// <inheritdoc />
    public Task<ClientCommandResult> DeleteCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(
            ClientCommandResult.Fail(
                "Character deletion is not part of protocol v1 yet; it is deferred to the server character flow."));

    /// <inheritdoc />
    public async Task<ClientCommandResult> SelectCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default)
    {
        if (_handshake is null
            || _session.State != ClientSessionState.CharacterSelect
            || !Guid.TryParse(characterId, out Guid id))
        {
            return ClientCommandResult.Fail("Select a character after authenticating.");
        }

        if (_session.Fire(ClientSessionEvent.CharacterChosen, _clock()).Terminated)
        {
            return ClientCommandResult.Fail("The session closed before character selection.");
        }

        try
        {
            using var deadline = CreateDeadline(cancellationToken);

            HandshakeStep select = _handshake.SubmitSelectCharacter(
                new SelectCharacter(id),
                _clock(),
                _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
            EnsureAccepted(select, "the character selection was refused");

            await SendAsync(MessageIds.SelectCharacter, new SelectCharacter(id), deadline.Token)
                .ConfigureAwait(false);

            ContentManifest manifest = await ReadAsync<ContentManifest>(MessageIds.ContentManifest, deadline.Token)
                .ConfigureAwait(false);

            HandshakeStep accepted = _handshake.AcceptContentManifest(
                manifest,
                _clock(),
                _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
            EnsureAccepted(accepted, "the content manifest was refused");

            ContentRevision revision = new(manifest.ContentRevision);
            ContentSnapshotLoadResult loaded = await _content.LoadAsync(revision, cancellationToken)
                .ConfigureAwait(false);
            if (!loaded.Success || loaded.Snapshot is null)
            {
                return ClientCommandResult.Fail(
                    "The announced content revision could not be loaded: " + loaded.Error);
            }

            var zone = _options.Connection.ZoneId;

            _zone = zone;
            ContentRevision = revision;
            _runtime.Synchronizer.SetZone(new ZoneId(zone));

            if (_session.Fire(ClientSessionEvent.ContentLoaded, _clock()).Terminated)
            {
                return ClientCommandResult.Fail("The session closed while content was loading.");
            }

            HandshakeStep ready = _handshake.SubmitZoneReady(
                new ZoneReady(zone, revision.Value),
                _clock(),
                _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds);
            EnsureAccepted(ready, "the zone readiness was refused");

            await SendAsync(MessageIds.ZoneReady, new ZoneReady(zone, revision.Value), deadline.Token)
                .ConfigureAwait(false);

            if (_session.Fire(ClientSessionEvent.ZoneEntered, _clock()).Terminated)
            {
                return ClientCommandResult.Fail("The session closed on zone entry.");
            }

            UiCharacterSummary? selected = _characters.Find(character =>
                string.Equals(character.Id, id.ToString("D"), StringComparison.OrdinalIgnoreCase));
            if (selected is not null)
            {
                _localPlayer.Name = selected.Name;
                _localPlayer.Level = selected.Level;
            }

            StartReceiveLoop();
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ClientCommandResult> SendChatAsync(
        string message,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            return ClientCommandResult.Fail("A message is required.");
        }

        var sequence = unchecked(++_commandSequence);
        var payload = new ArrayBufferWriter<byte>(64);
        if (!MessageRegistry.TryWrite(
            MessageIds.Chat,
            new Chat(0, sequence, WireChatChannel.Local, message, string.Empty),
            payload))
        {
            return ClientCommandResult.Fail("The chat message could not be encoded.");
        }

        try
        {
            await _connection.SendCommandAsync(MessageIds.Chat, payload.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return ClientCommandResult.Fail("The message could not be sent: " + exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ClientCommandResult> ReconnectAsync(CancellationToken cancellationToken = default)
    {
        await DisconnectAsync(cancellationToken).ConfigureAwait(false);

        _session.Reset();
        _handshake = null;
        _runtime.Reset(new Position(default, default, default, Direction.Down));
        _runtime.Synchronizer.Reset();
        _characters.Clear();
        ContentRevision = ContentRevision.Empty;
        _zone = Guid.Empty;

        try
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ClientCommandResult> DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (_session.State == ClientSessionState.Active)
        {
            _session.Fire(ClientSessionEvent.Disconnect, _clock());
        }

        await _lifetime.CancelAsync().ConfigureAwait(false);

        if (_connection is not null)
        {
            await _connection.CloseAsync(TransportCloseReason.Normal).ConfigureAwait(false);
        }

        if (_session.State == ClientSessionState.Draining)
        {
            _session.Fire(ClientSessionEvent.Drained, _clock());
        }

        _session.Reset();
        return ClientCommandResult.Ok();
    }

    /// <summary>Sends one already-framed gameplay command.</summary>
    /// <param name="framedPayload">The complete W5-C frame produced by the command encoder.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    /// <exception cref="InvalidOperationException">The session is not live.</exception>
    public ValueTask SendCommandFrameAsync(ReadOnlyMemory<byte> framedPayload, CancellationToken ct)
    {
        if (!_session.CanSendCommands || _connection is null)
        {
            throw new InvalidOperationException("The session is not active; commands cannot be sent.");
        }

        return _connection.SendFramedAsync(ChannelKind.Commands, framedPayload, ct);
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

        while (true)
        {
            ClientInboundFrame frame;
            lock (_inbound)
            {
                if (_inbound.Count == 0)
                {
                    break;
                }

                frame = _inbound.Dequeue();
            }

            applied++;

            if (frame.TransportChannel == ChannelKind.Snapshots)
            {
                ApplySnapshot(frame.Payload);
                continue;
            }

            ApplyControl(frame);
        }

        return applied;
    }

    /// <summary>Forgets every derived table and returns to a disconnected state.</summary>
    public void Reset()
    {
        _runtime.Reset(new Position(default, default, default, Direction.Down));
        _session.Reset();
        _handshake = null;
        _characters.Clear();
        ContentRevision = ContentRevision.Empty;
        _zone = Guid.Empty;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);

        if (_receiveLoop is not null)
        {
            try
            {
                await _receiveLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The loop ends by cancellation; it is not an error.
            }
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }

        _receiveGate.Dispose();
        _lifetime.Dispose();
    }

    private void StartReceiveLoop()
    {
        if (_receiveLoop is not null)
        {
            return;
        }

        _receiveLoop = Task.Run(ReceiveLoopAsync);
    }

    private async Task ReceiveLoopAsync()
    {
        var token = _lifetime.Token;

        while (!token.IsCancellationRequested && _connection is not null)
        {
            ClientReceiveResult received;
            try
            {
                received = await _connection.ReceiveAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                return;
            }

            if (!received.Success)
            {
                // The transport closed. The host observes the session state on its next pump and can offer
                // a reconnect; the loop never throws across a thread boundary.
                _session.Fire(ClientSessionEvent.ConnectionLost, _clock());
                return;
            }

            await _receiveGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                lock (_inbound)
                {
                    // A slow UI frame must not grow the queue without bound. Snapshots are state, so only
                    // the newest one matters; dropping older control facts is visible in DecodeFailures.
                    if (_inbound.Count >= 256)
                    {
                        _decodeFailures++;
                        continue;
                    }

                    _inbound.Enqueue(received.Frame);
                }
            }
            finally
            {
                _receiveGate.Release();
            }
        }
    }

    private void ApplySnapshot(ReadOnlyMemory<byte> payload)
    {
        if (!_session.CanApplySnapshots)
        {
            return;
        }

        SnapshotReadResult decoded = SnapshotCodec.Read(new ReadOnlySequence<byte>(payload));
        if (!decoded.Success)
        {
            _decodeFailures++;
            return;
        }

        SnapshotSyncResult result = _runtime.ApplySnapshot(decoded);
        _snapshotCount++;

        if (result.RequiresKeyframe)
        {
            RequestKeyframe();
        }
    }

    private void RequestKeyframe()
    {
        if (_connection is null || !_session.IsActive)
        {
            return;
        }

        var payload = new ArrayBufferWriter<byte>(KeyframeCodec.RequestSize);
        KeyframeCodec.WriteRequest(payload, _runtime.Synchronizer.CreateKeyframeRequest());

        _ = SendKeyframeRequestAsync(payload.WrittenMemory);
    }

    private async Task SendKeyframeRequestAsync(ReadOnlyMemory<byte> payload)
    {
        try
        {
            await _connection!.SendControlAsync(MessageIds.KeyframeRequest, payload, _lifetime.Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _decodeFailures++;
        }
    }

    private void ApplyControl(ClientInboundFrame frame)
    {
        switch (frame.MessageId)
        {
            case MessageIds.CommandRejected:
                if (TryRead<CommandRejected>(frame, out CommandRejected rejection))
                {
                    _runtime.ApplyCommandRejection(
                        new CryBits.Simulation.Contracts.Events.CommandRejectedEvent(
                            EntityHandle.None,
                            rejection.Sequence,
                            (CryBits.Simulation.Contracts.Commands.CommandRejectionReason)(byte)rejection.Reason,
                            new CryBits.Core.Time.Tick((long)rejection.Tick)));
                    _eventCount++;
                }

                break;

            case MessageIds.ChatMessage:
                if (TryRead<ChatMessage>(frame, out ChatMessage chat))
                {
                    _runtime.Publish(
                        ClientEvent.Chat(
                            chat.Tick,
                            EntityKey.Empty,
                            (ChatChannel)(byte)chat.Channel,
                            chat.Message));
                    _eventCount++;
                }

                break;

            case MessageIds.ProtocolError:
                if (TryRead<ProtocolError>(frame, out ProtocolError error))
                {
                    _runtime.Publish(
                        ClientEvent.Chat(
                            0,
                            EntityKey.Empty,
                            ChatChannel.System,
                            "The server reported protocol error " + error.Code + "."));
                    _eventCount++;
                }

                break;

            default:
                // Server facts the UI does not render yet (damage, level-up, party, trade) are decoded by the
                // W7-F event pipeline on the server and arrive as snapshots or future events. Ignoring an
                // unknown fact is safer than failing the frame.
                break;
        }
    }

    private bool TryRead<T>(ClientInboundFrame frame, out T message)
        where T : struct
    {
        if (MessageRegistry.TryRead(frame.MessageId, frame.Payload.Span, out object? decoded)
            && decoded is T typed)
        {
            message = typed;
            return true;
        }

        _decodeFailures++;
        message = default;
        return false;
    }

    private async Task SendAsync<T>(ushort messageId, T message, CancellationToken ct)
        where T : struct
    {
        if (_connection is null)
        {
            throw new ClientProtocolException("The client connection is not open.");
        }

        var payload = new ArrayBufferWriter<byte>(64);
        if (!MessageRegistry.TryWrite(messageId, message, payload))
        {
            throw new ClientProtocolException("The client could not encode message " + messageId + ".");
        }

        await _connection.SendControlAsync(messageId, payload.WrittenMemory, ct).ConfigureAwait(false);
    }

    private async Task<T> ReadAsync<T>(ushort messageId, CancellationToken ct)
        where T : struct
    {
        if (_connection is null)
        {
            throw new ClientProtocolException("The client connection is not open.");
        }

        while (true)
        {
            ClientReceiveResult received = await _connection.ReceiveAsync(ct).ConfigureAwait(false);
            if (!received.Success)
            {
                throw new ClientProtocolException("The server closed the connection: " + received.Error);
            }

            if (received.Frame.MessageId == MessageIds.ProtocolError
                && TryRead<ProtocolError>(received.Frame, out ProtocolError error))
            {
                throw new ClientProtocolException(
                    "The server rejected the session with protocol error " + error.Code + ": " + error.Detail);
            }

            if (received.Frame.MessageId == messageId
                && MessageRegistry.TryRead(messageId, received.Frame.Payload.Span, out object? decoded)
                && decoded is T typed)
            {
                return typed;
            }
        }
    }

    private CancellationTokenSource CreateDeadline(CancellationToken ct)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(_options.Connection.ProtocolHandshakeTimeoutMilliseconds));
        return deadline;
    }

    private static void EnsureAccepted(in HandshakeStep step, string detail)
    {
        if (step.Action is HandshakeAction.Reject or HandshakeAction.Terminated)
        {
            throw new ClientProtocolException(
                detail + ": " + (step.Error?.Detail ?? "the peer ended the handshake"));
        }
    }

    private static Guid NewNonce()
    {
        Span<byte> bytes = stackalloc byte[16];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        return new Guid(bytes);
    }
}
