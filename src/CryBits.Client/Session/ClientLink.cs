using CryBits.Client.Connection;
using CryBits.Client.Modules;
using CryBits.Client.Startup;
using CryBits.Core.Hashing;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;
using System.Buffers;

namespace CryBits.Client.Session;

/// <summary>The connection to the server: transport, handshake and request/response control messages.</summary>
public sealed class ClientLink
{
    private readonly ClientSession _session;
    private readonly ClientFrameDecoder _decoder;
    private readonly Func<long> _clock;
    private readonly IClientConnectionFactory _connections;
    private readonly ClientCompositionOptions _options;
    private readonly ClientModuleHost _modules;
    private readonly ContentHash _contractHash;
    private CancellationTokenSource? _lifetime;

    internal ClientLink(
        IClientConnectionFactory connections,
        ClientCompositionOptions options,
        ClientModuleHost modules,
        ContentHash contractHash,
        ClientSession session,
        ClientFrameDecoder decoder,
        Func<long> clock)
    {
        _connections = connections;
        _options = options;
        _modules = modules;
        _contractHash = contractHash;
        _session = session;
        _decoder = decoder;
        _clock = clock;
    }

    internal IClientConnection? Connection { get; set; }

    internal ClientHandshake? Handshake { get; set; }

    internal long Now => _clock();

    /// <summary>When the step of the handshake started now has to be answered.</summary>
    internal long HandshakeDeadline => _clock() + _options.Connection.ProtocolHandshakeTimeoutMilliseconds;

    /// <summary>World ticks that had passed when the server's ticks started.</summary>
    public ulong ClockOffset { get; private set; }

    /// <summary>The server's ticks per second.</summary>
    public int TickRate { get; private set; } = 30;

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

        CancellationToken lifetime = EnsureLifetime().Token;
        _session.Fire(ClientSessionEvent.Connect, _clock());

        try
        {
            Connection = await _connections.ConnectAsync(ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _session.Fire(ClientSessionEvent.ConnectionLost, _clock());
            throw new ClientProtocolException("The server is unreachable: " + exception.Message, exception);
        }

        _session.Fire(ClientSessionEvent.Connected, _clock());

        Handshake = new ClientHandshake(
            new ClientHandshakeOptions(
                new ProtocolVersion(1, 0),
                _modules is { } modules ? NetworkContract.HashFor(modules.Model) : NetworkContract.Hash,
                _options.Connection.ClientVersion,
                Guid.Empty,
                Capabilities: (ulong)ProtocolCapabilities.Snapshots,
                RequiredCapabilities: (ulong)ProtocolCapabilities.Snapshots,
                Contract: _modules is { } summary
                    ? NetworkContract.SummaryFor(summary.Model)
                    : NetworkContract.DevelopmentSummary));

        HandshakeStep begin = Handshake.Begin();
        EnsureAccepted(begin, "the handshake could not start");

        using var deadline = CreateDeadline(ct);
        await SendAsync(MessageIds.ClientHello, Handshake.CreateHello(), deadline.Token).ConfigureAwait(false);

        ServerHello hello = await ReadAsync<ServerHello>(MessageIds.ServerHello, deadline.Token)
            .ConfigureAwait(false);
        HandshakeStep accepted = Handshake.AcceptServerHello(
            hello,
            _clock(),
            HandshakeDeadline);
        EnsureAccepted(accepted, "the server hello was refused");
        KeepClock(hello);

        _session.Fire(ClientSessionEvent.HandshakeSucceeded, _clock());
    }

    internal void KeepClock(in ServerHello hello)
    {
        ClockOffset = hello.ClockOffset;
        TickRate = Math.Max(1, (int)hello.TickRate);
    }

    internal async Task SendAsync<T>(ushort messageId, T message, CancellationToken ct)
        where T : struct
    {
        if (Connection is null)
        {
            throw new ClientProtocolException("The client connection is not open.");
        }

        var payload = new ArrayBufferWriter<byte>(64);
        if (!MessageRegistry.TryWrite(messageId, message, payload))
        {
            throw new ClientProtocolException("The client could not encode message " + messageId + ".");
        }

        await Connection.SendControlAsync(messageId, payload.WrittenMemory, ct).ConfigureAwait(false);
    }

    internal async Task<T> ReadAsync<T>(ushort messageId, CancellationToken ct)
        where T : struct
    {
        if (Connection is null)
        {
            throw new ClientProtocolException("The client connection is not open.");
        }

        while (true)
        {
            ClientReceiveResult received = await Connection.ReceiveAsync(ct).ConfigureAwait(false);
            if (!received.Success)
            {
                throw new ClientProtocolException("The server closed the connection: " + received.Error);
            }

            if (received.Frame.MessageId == MessageIds.ProtocolError
                && _decoder.TryRead<ProtocolError>(received.Frame, out ProtocolError error))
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

    internal CancellationTokenSource EnsureLifetime()
    {
        // Every connection attempt owns a fresh lifetime. Cancelling the previous attempt must never
        // poison a later login or reconnect.
        return _lifetime ??= new CancellationTokenSource();
    }

    internal CancellationTokenSource CreateDeadline(CancellationToken ct)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct, EnsureLifetime().Token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(_options.Connection.ProtocolHandshakeTimeoutMilliseconds));
        return deadline;
    }

    internal static void EnsureAccepted(in HandshakeStep step, string detail)
    {
        if (step.Action is HandshakeAction.Reject or HandshakeAction.Terminated)
        {
            throw new ClientProtocolException(
                detail + ": " + (step.Error?.Detail ?? "the peer ended the handshake"));
        }
    }

    internal static Guid NewNonce()
    {
        Span<byte> bytes = stackalloc byte[16];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        return new Guid(bytes);
    }

    /// <summary>Gives up the lifetime of this attempt, so the next one starts clean.</summary>
    internal CancellationTokenSource? TakeLifetime()
    {
        CancellationTokenSource? lifetime = _lifetime;
        _lifetime = null;
        return lifetime;
    }

    /// <summary>Closes and releases the connection, if one is open.</summary>
    internal async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (Connection is null)
        {
            return;
        }

        IClientConnection connection = Connection;
        Connection = null;
        try
        {
            await connection.CloseAsync(TransportCloseReason.Normal).AsTask().WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A bounded close is allowed to give up; the transport is already being torn down.
        }
        finally
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
