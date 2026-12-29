using System.Collections.Concurrent;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Security;
using CryBits.Server.Options;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Setup;

namespace CryBits.Cli.Mcp.Replay;

/// <summary>
/// The two places where a replayed server differs from a real one: connections get the recorded session
/// identities, because commands of one tick run in that order, and nothing a client sends reaches the
/// simulation, because the recording already holds it.
/// </summary>
internal sealed class ReplayPorts : IServerTransportFactory, ISessionCommandSink
{
    /// <summary>The identities the next connections get.</summary>
    public ConcurrentQueue<SessionId> NextSessions { get; } = new();

    /// <summary>Where the server listens.</summary>
    public TransportAddress Address { get; private set; }

    /// <summary>The connect-token authority shared with the in-process login endpoint.</summary>
    public ConnectTokenAuthority? Authority { get; set; }

    public async ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken)
    {
        var listener = await new UdpServerTransportFactory(
            new ServerNetworkOptions { ListenPort = 0 },
            maxSessions: 64,
            authority: Authority ?? throw new InvalidOperationException("The login authority is not set yet.")
        )
            .CreateAsync(cancellationToken)
            .ConfigureAwait(false);
        Address = listener.LocalAddress;
        return new Listener(listener, NextSessions);
    }

    public bool TryEnqueue(in SessionCommand command) => true;

    private sealed class Listener(ITransportListener inner, ConcurrentQueue<SessionId> next) : ITransportListener
    {
        public TransportAddress LocalAddress => inner.LocalAddress;

        public async ValueTask<ISessionChannel> AcceptAsync(CancellationToken ct)
        {
            var channel = await inner.AcceptAsync(ct).ConfigureAwait(false);
            return next.TryDequeue(out var id) ? new Channel(channel, id) : channel;
        }

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class Channel(ISessionChannel inner, SessionId id) : ISessionChannel
    {
        public SessionId Id => id;

        public TransportCapabilities Capabilities => inner.Capabilities;

        public string? RemoteAddress => inner.RemoteAddress;

        public ConnectionMetrics Metrics => inner.Metrics;

        public TransportCloseReason? CloseReason => inner.CloseReason;

        public SecureSessionClaims? SecureClaims => inner.SecureClaims;

        public bool IsTrustedLoopback => inner.IsTrustedLoopback;

        public ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct) =>
            inner.SendAsync(payload, options, ct);

        public ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct) => inner.ReceiveAsync(ct);

        public ValueTask CloseAsync(TransportCloseReason reason) => inner.CloseAsync(reason);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
