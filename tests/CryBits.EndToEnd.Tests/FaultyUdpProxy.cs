using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using CryBits.Core.Determinism;
using CryBits.Networking.Abstractions;

namespace CryBits.EndToEnd.Tests;

/// <summary>
/// A real UDP relay on this computer that drops, delays, repeats and reorders datagrams with a fixed
/// seed, so a slice test can run over a bad link without changing the server or client code.
/// </summary>
internal sealed class FaultyUdpProxy : IAsyncDisposable
{
    private readonly Socket _front;
    private readonly IPEndPoint _server;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<IPEndPoint, Session> _sessions = [];
    private readonly Lock _lock = new();
    private readonly Task _accept;
    private int _sessionOrdinal;

    /// <summary>Creates a proxy with the conventional delay/loss settings.</summary>
    /// <param name="server">The real server address.</param>
    /// <param name="delay">The one-way base delay.</param>
    /// <param name="lossPermille">How often a datagram is dropped, in permille.</param>
    /// <param name="jitter">The uniform jitter upper bound, when any.</param>
    public FaultyUdpProxy(TransportAddress server, TimeSpan delay, int lossPermille, TimeSpan? jitter = null)
        : this(
            server,
            new FaultProfile(
                "custom",
                0xE05_0700_1000UL,
                LossPermille: lossPermille,
                Delay: delay,
                Jitter: jitter ?? TimeSpan.Zero
            )
        ) { }

    /// <summary>Creates a proxy for one matrix condition.</summary>
    /// <param name="server">The real server address.</param>
    /// <param name="profile">The seeded condition to apply in both directions.</param>
    public FaultyUdpProxy(TransportAddress server, FaultProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.ReorderPermille > 0 && profile.ReorderDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(profile),
                "A non-zero reorder rate needs a positive reorder delay."
            );
        }

        if (profile.DuplicationPermille > 0 && profile.DuplicateDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(profile),
                "A non-zero duplication rate needs a positive duplicate delay."
            );
        }

        Profile = profile;
        _server = new IPEndPoint(IPAddress.Parse(server.Host), server.Port);
        _front = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _front.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        Port = ((IPEndPoint)_front.LocalEndPoint!).Port;
        _accept = Task.Run(AcceptAsync);
    }

    /// <summary>The local loopback port the clients connect to.</summary>
    public int Port { get; }

    /// <summary>The loopback address and port clients connect to.</summary>
    public string Address => "127.0.0.1:" + Port;

    /// <summary>The seeded condition applied in both directions.</summary>
    public FaultProfile Profile { get; }

    /// <summary>The fixed seed of the condition.</summary>
    public ulong Seed => Profile.Seed;

    /// <summary>The datagrams the proxy dropped, in both directions.</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>The datagrams the proxy sent a second time.</summary>
    public long Duplicated => Interlocked.Read(ref _duplicated);

    /// <summary>The datagrams the proxy held back so that later ones overtook them.</summary>
    public long Reordered => Interlocked.Read(ref _reordered);

    /// <summary>The datagrams the proxy forwarded, in both directions.</summary>
    public long Forwarded => Interlocked.Read(ref _forwarded);

    /// <summary>Whether every datagram is retained in <see cref="Captured"/> for packet-capture checks.</summary>
    public bool Capture { get; set; }

    /// <summary>The captured raw datagrams, when <see cref="Capture"/> is enabled.</summary>
    public ConcurrentQueue<byte[]> Captured { get; } = new();

    /// <summary>Stops the relay and releases both sockets.</summary>
    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _front.Dispose();
        List<Session> sessions;
        lock (_lock)
        {
            sessions = [.. _sessions.Values];
        }

        foreach (var session in sessions)
        {
            session.Dispose();
        }

        try
        {
            await _accept.ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }

        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        var buffer = new byte[65_535];
        EndPoint any = new IPEndPoint(IPAddress.Any, 0);
        while (!_stop.IsCancellationRequested)
        {
            SocketReceiveFromResult received;
            try
            {
                received = await _front
                    .ReceiveFromAsync(buffer, SocketFlags.None, any, _stop.Token)
                    .ConfigureAwait(false);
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
                if (!_sessions.TryGetValue(client, out var existing))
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
#pragma warning disable IDE0032 // Both counters are passed by ref to Interlocked; a property cannot be.
    private long _duplicated;
    private long _reordered;
#pragma warning restore IDE0032

    private sealed class Session : IDisposable
    {
        private readonly FaultyUdpProxy _proxy;
        private readonly IPEndPoint _client;
        private readonly Socket _upstream;
        private DeterministicRandom _random;
        private readonly Lock _randomLock = new();
        private readonly CancellationTokenSource _stop;

        public Session(FaultyUdpProxy proxy, IPEndPoint client)
        {
            _proxy = proxy;
            _client = client;
            _stop = CancellationTokenSource.CreateLinkedTokenSource(proxy._stop.Token);
            _upstream = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            _upstream.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            var ordinal = (ulong)Interlocked.Increment(ref proxy._sessionOrdinal);
            _random = DeterministicRandom.Create(proxy.Profile.Seed ^ (ordinal * 0x9E37_79B9_7F4A_7C15UL));
            _ = Task.Run(ReceiveRepliesAsync);
        }

        public void FromClient(byte[] data) => _ = SendAsync(data, toServer: true);

        private async Task ReceiveRepliesAsync()
        {
            var buffer = new byte[65_535];
            EndPoint any = new IPEndPoint(IPAddress.Any, 0);
            while (!_stop.IsCancellationRequested)
            {
                SocketReceiveFromResult received;
                try
                {
                    received = await _upstream
                        .ReceiveFromAsync(buffer, SocketFlags.None, any, _stop.Token)
                        .ConfigureAwait(false);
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

            var profile = _proxy.Profile;
            bool lost;
            bool duplicate;
            TimeSpan delay;
            TimeSpan duplicateDelay;

            lock (_randomLock)
            {
                // Every datagram draws the same four values in the same order, so a fixed seed always
                // decides the same loss, duplication, reorder and jitter pattern.
                var lossDraw = _random.NextInt32(1000);
                var duplicateDraw = _random.NextInt32(1000);
                var reorderDraw = _random.NextInt32(1000);
                var jitterMs =
                    profile.Jitter > TimeSpan.Zero
                        ? _random.NextInt32(Math.Max(1, (int)profile.Jitter.TotalMilliseconds + 1))
                        : 0;
                var reorderFactor = 1 + _random.NextInt32(4);

                lost = profile.LossPermille > 0 && lossDraw < profile.LossPermille;
                duplicate = profile.DuplicationPermille > 0 && duplicateDraw < profile.DuplicationPermille;
                var reordered = profile.ReorderPermille > 0 && reorderDraw < profile.ReorderPermille;

                if (!lost && reordered)
                {
                    Interlocked.Increment(ref _proxy._reordered);
                }

                if (!lost && duplicate)
                {
                    Interlocked.Increment(ref _proxy._duplicated);
                }

                delay =
                    profile.Delay
                    + TimeSpan.FromMilliseconds(jitterMs)
                    + (reordered ? profile.ReorderDelay * reorderFactor : TimeSpan.Zero);
                duplicateDelay = profile.DuplicateDelay;
            }

            if (lost)
            {
                _proxy.Record(forwarded: false);
                return;
            }

            var first = ForwardAsync(data, toServer, delay);
            if (!duplicate)
            {
                await first.ConfigureAwait(false);
                return;
            }

            var second = ForwardAsync(data, toServer, delay + duplicateDelay);
            await Task.WhenAll(first, second).ConfigureAwait(false);
        }

        private async Task ForwardAsync(byte[] data, bool toServer, TimeSpan delay)
        {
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
                    await _upstream
                        .SendToAsync(data, SocketFlags.None, _proxy._server, _stop.Token)
                        .ConfigureAwait(false);
                }
                else
                {
                    await _proxy._front.SendToAsync(data, SocketFlags.None, _client, _stop.Token).ConfigureAwait(false);
                }

                _proxy.Record(forwarded: true);
            }
            catch (Exception exception)
                when (exception is OperationCanceledException or ObjectDisposedException or SocketException) { }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _upstream.Dispose();
            _stop.Dispose();
        }
    }
}
