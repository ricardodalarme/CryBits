using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using CryBits.Core.Determinism;
using CryBits.Networking.Abstractions;

namespace CryBits.EndToEnd.Tests;

/// <summary>
/// A real UDP relay on this computer that delays and drops datagrams, so a slice test can run over a bad
/// link without changing the server or client code.
/// </summary>
internal sealed class FaultyUdpProxy : IAsyncDisposable
{
    private readonly Socket _front;
    private readonly IPEndPoint _server;
    private readonly TimeSpan _delay;
    private readonly TimeSpan _jitter;
    private readonly int _dropEvery;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<IPEndPoint, Session> _sessions = [];
    private readonly Lock _lock = new();
    private readonly Task _accept;
    private int _sessionOrdinal;

    public FaultyUdpProxy(TransportAddress server, TimeSpan delay, int lossPermille, TimeSpan? jitter = null)
    {
        _delay = delay;
        _jitter = jitter ?? TimeSpan.Zero;
        _dropEvery = lossPermille > 0 ? Math.Max(1, 1000 / lossPermille) : 0;
        _server = new IPEndPoint(IPAddress.Parse(server.Host), server.Port);
        _front = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _front.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        Port = ((IPEndPoint)_front.LocalEndPoint!).Port;
        _accept = Task.Run(AcceptAsync);
    }

    public int Port { get; }

    public string Address => "127.0.0.1:" + Port;

    /// <summary>The datagrams the proxy dropped, in both directions.</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>The datagrams the proxy forwarded, in both directions.</summary>
    public long Forwarded => Interlocked.Read(ref _forwarded);

    /// <summary>Whether every datagram is retained in <see cref="Captured"/> for packet-capture checks.</summary>
    public bool Capture { get; set; }

    /// <summary>The captured raw datagrams, when <see cref="Capture"/> is enabled.</summary>
    public ConcurrentQueue<byte[]> Captured { get; } = new();

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _front.Dispose();
        List<Session> sessions;
        lock (_lock)
        {
            sessions = [.. _sessions.Values];
        }

        foreach (Session session in sessions)
        {
            session.Dispose();
        }

        try
        {
            await _accept.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        byte[] buffer = new byte[65_535];
        EndPoint any = new IPEndPoint(IPAddress.Any, 0);
        while (!_stop.IsCancellationRequested)
        {
            SocketReceiveFromResult received;
            try
            {
                received = await _front.ReceiveFromAsync(buffer, SocketFlags.None, any, _stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                continue;
            }

            var client = (IPEndPoint)received.RemoteEndPoint;
            Session session;
            lock (_lock)
            {
                if (!_sessions.TryGetValue(client, out Session? existing))
                {
                    existing = new Session(this, client);
                    _sessions.Add(client, existing);
                }

                session = existing;
            }

            session.FromClient(buffer.AsSpan(0, received.ReceivedBytes).ToArray());
        }
    }

    private void Record(bool forwarded)
    {
        if (forwarded)
        {
            Interlocked.Increment(ref _forwarded);
        }
        else
        {
            Interlocked.Increment(ref _dropped);
        }
    }

    private long _forwarded;
    private long _dropped;

    private sealed class Session : IDisposable
    {
        private readonly FaultyUdpProxy _proxy;
        private readonly IPEndPoint _client;
        private readonly Socket _upstream;
        private readonly DeterministicRandom _random;
        private readonly Lock _randomLock = new();
        private readonly CancellationTokenSource _stop;
        private int _datagramOrdinal;

        public Session(FaultyUdpProxy proxy, IPEndPoint client)
        {
            _proxy = proxy;
            _client = client;
            _stop = CancellationTokenSource.CreateLinkedTokenSource(proxy._stop.Token);
            _upstream = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            _upstream.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            _random = DeterministicRandom.Create((ulong)Interlocked.Increment(ref proxy._sessionOrdinal) * 7919UL + 17UL);
            _ = Task.Run(ReceiveRepliesAsync);
        }

        public void FromClient(byte[] data) => _ = SendAsync(data, toServer: true);

        private async Task ReceiveRepliesAsync()
        {
            byte[] buffer = new byte[65_535];
            EndPoint any = new IPEndPoint(IPAddress.Any, 0);
            while (!_stop.IsCancellationRequested)
            {
                SocketReceiveFromResult received;
                try
                {
                    received = await _upstream.ReceiveFromAsync(buffer, SocketFlags.None, any, _stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    continue;
                }

                _ = SendAsync(buffer.AsSpan(0, received.ReceivedBytes).ToArray(), toServer: false);
            }
        }

        private async Task SendAsync(byte[] data, bool toServer)
        {
            if (_proxy.Capture)
            {
                _proxy.Captured.Enqueue(data);
            }

            int jitterMs;
            lock (_randomLock)
            {
                jitterMs = _proxy._jitter > TimeSpan.Zero
                    ? _random.NextInt32(Math.Max(1, (int)_proxy._jitter.TotalMilliseconds + 1))
                    : 0;
            }

            // Drop one in every N datagrams deterministically, so the loss is repeatable and always present.
            int ordinal = Interlocked.Increment(ref _datagramOrdinal);
            if (_proxy._dropEvery > 0 && ordinal % _proxy._dropEvery == 0)
            {
                _proxy.Record(forwarded: false);
                return;
            }

            TimeSpan delay = _proxy._delay + TimeSpan.FromMilliseconds(jitterMs);
            if (delay > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(delay, _stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            try
            {
                if (toServer)
                {
                    await _upstream.SendToAsync(data, SocketFlags.None, _proxy._server, _stop.Token).ConfigureAwait(false);
                }
                else
                {
                    await _proxy._front.SendToAsync(data, SocketFlags.None, _client, _stop.Token).ConfigureAwait(false);
                }

                _proxy.Record(forwarded: true);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
            {
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _upstream.Dispose();
            _stop.Dispose();
        }
    }
}
