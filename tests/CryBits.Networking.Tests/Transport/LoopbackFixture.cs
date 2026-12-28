using System.Buffers.Binary;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Loopback;

namespace CryBits.Networking.Tests.Transport;

/// <summary>
/// A connected loopback client and server, plus the network that drives them.
/// </summary>
internal sealed class LoopbackFixture : IAsyncDisposable
{
    private static readonly TransportAddress Address = new("127.0.0.1", 47000);

    private readonly LoopbackTransportListener _listener;
    private readonly LoopbackTransportClient _client;

    private LoopbackFixture(
        LoopbackNetwork network,
        LoopbackTransportListener listener,
        LoopbackTransportClient client,
        LoopbackSession clientSession,
        LoopbackSession serverSession
    )
    {
        Network = network;
        _listener = listener;
        _client = client;
        Client = clientSession;
        Server = serverSession;
    }

    public LoopbackNetwork Network { get; }

    public ISessionChannel Client { get; }

    public ISessionChannel Server { get; }

    /// <summary>The client session as the concrete loopback type, for loopback-specific assertions.</summary>
    public LoopbackSession ClientSession => (LoopbackSession)Client;

    /// <summary>The server session as the concrete loopback type, for loopback-specific assertions.</summary>
    public LoopbackSession ServerSession => (LoopbackSession)Server;

    public static async Task<LoopbackFixture> CreateAsync(LoopbackNetworkOptions? options = null, ulong faultSeed = 0)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var network = new LoopbackNetwork(options);
        var listener = network.CreateListener(Address);
        var client = (LoopbackTransportClient)network.CreateClient(faultSeed);

        var clientSession = await client.ConnectAsync(Address, cancellationToken);
        var serverSession = await listener.AcceptAsync(cancellationToken);

        return new LoopbackFixture(
            network,
            listener,
            client,
            (LoopbackSession)clientSession,
            (LoopbackSession)serverSession
        );
    }

    public async ValueTask DisposeAsync()
    {
        await _client.DisposeAsync();
        await _listener.DisposeAsync();
    }
}

/// <summary>
/// Helpers shared by the transport tests.
/// </summary>
internal static class TestSessions
{
    /// <summary>A timeout that turns a hung transport into a failing test instead of a stuck run.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public static async Task<TransportReceiveResult> ReceiveAsync(
        ISessionChannel session,
        int payloadTimeoutMilliseconds = 5000
    ) =>
        await session
            .ReceiveAsync(TestContext.Current.CancellationToken)
            .AsTask()
            .WaitAsync(TimeSpan.FromMilliseconds(payloadTimeoutMilliseconds));

    /// <summary>Receives until the session reports closed. Call it only after closing the session.</summary>
    public static async Task<List<TransportReceiveResult>> DrainAsync(ISessionChannel session)
    {
        var results = new List<TransportReceiveResult>();

        while (true)
        {
            var result = await ReceiveAsync(session);

            if (!result.Success)
            {
                return results;
            }

            results.Add(result);
        }
    }

    /// <summary>Receives payloads until the session stays idle for <paramref name="idleMilliseconds"/>.</summary>
    /// <param name="session">The session to drain without closing it.</param>
    /// <param name="idleMilliseconds">How long to wait for one more payload before declaring the queue empty.</param>
    /// <returns>The payloads that were ready.</returns>
    public static async Task<List<TransportReceiveResult>> DrainAvailableAsync(
        ISessionChannel session,
        int idleMilliseconds = 10
    )
    {
        var results = new List<TransportReceiveResult>();

        while (true)
        {
            using var idle = new CancellationTokenSource(TimeSpan.FromMilliseconds(idleMilliseconds));

            try
            {
                var result = await session.ReceiveAsync(idle.Token);

                if (!result.Success)
                {
                    return results;
                }

                results.Add(result);
            }
            catch (OperationCanceledException)
            {
                return results;
            }
        }
    }

    public static byte[] Payload(int value, int length = 4)
    {
        var payload = new byte[length];
        BinaryPrimitives.WriteInt32LittleEndian(payload, value);

        for (var index = 4; index < length; index++)
        {
            payload[index] = (byte)value;
        }

        return payload;
    }

    public static int ReadValue(ReadOnlyMemory<byte> payload) => BinaryPrimitives.ReadInt32LittleEndian(payload.Span);

    public static SendOptions Send(ChannelKind channel, DeliveryMode delivery = DeliveryMode.ReliableOrdered) =>
        new(channel, delivery);
}
