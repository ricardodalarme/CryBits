using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace CryBits.Net.Tests;

/// <summary>A UDP relay on 127.0.0.1 that limits how fast the server's datagrams reach one client.</summary>
internal sealed class SlowLink : IAsyncDisposable
{
    // A router drops what it cannot queue. An endless queue would only fill with resends.
    private readonly Channel<byte[]> _queue = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(32) { FullMode = BoundedChannelFullMode.DropWrite });

    private readonly UdpClient _front = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly UdpClient _back = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly CancellationTokenSource _stop = new();
    private readonly IPEndPoint _server;
    private readonly Task _pumps;
    private volatile IPEndPoint? _client;
    private volatile bool _cut;

    public SlowLink(int serverPort, int bytesPerSecond)
    {
        _server = new IPEndPoint(IPAddress.Loopback, serverPort);
        _pumps = Task.WhenAll(Task.Run(UpAsync), Task.Run(QueueAsync), Task.Run(() => DownAsync(bytesPerSecond)));
    }

    public int Port => ((IPEndPoint)_front.Client.LocalEndPoint!).Port;

    /// <summary>Loses every datagram from the server from now on.</summary>
    public void Cut() => _cut = true;

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _pumps;
        _front.Dispose();
        _back.Dispose();
        _stop.Dispose();
    }

    private async Task UpAsync()
    {
        try
        {
            while (true)
            {
                var datagram = await _front.ReceiveAsync(_stop.Token);
                _client = datagram.RemoteEndPoint;
                await _back.SendAsync(datagram.Buffer, _server, _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task QueueAsync()
    {
        try
        {
            while (true)
            {
                var datagram = await _back.ReceiveAsync(_stop.Token);
                if (!_cut)
                {
                    _queue.Writer.TryWrite(datagram.Buffer);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task DownAsync(int bytesPerSecond)
    {
        var clock = Stopwatch.StartNew();
        var free = TimeSpan.Zero;

        try
        {
            while (true)
            {
                var datagram = await _queue.Reader.ReadAsync(_stop.Token);
                if (_cut || _client is not { } client)
                {
                    continue;
                }

                // Each datagram occupies the link for its own length, so the rate holds on any timer.
                free = TimeSpan.FromTicks(Math.Max(free.Ticks, clock.Elapsed.Ticks))
                    + TimeSpan.FromSeconds((double)datagram.Length / bytesPerSecond);
                if (free - clock.Elapsed is var wait && wait > TimeSpan.FromMilliseconds(1))
                {
                    await Task.Delay(wait, _stop.Token);
                }

                await _front.SendAsync(datagram, client, _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
