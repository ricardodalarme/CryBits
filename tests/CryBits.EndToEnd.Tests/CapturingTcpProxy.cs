using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using CryBits.Networking.Abstractions;

namespace CryBits.EndToEnd.Tests;

/// <summary>A transparent loopback TCP relay that keeps every byte for a packet-capture assertion.</summary>
internal sealed class CapturingTcpProxy : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly IPEndPoint _upstream;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentBag<TcpClient> _clients = [];
    private readonly Task _accept;

    public CapturingTcpProxy(TransportAddress target)
    {
        _upstream = new IPEndPoint(IPAddress.Parse(target.Host), target.Port);
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _accept = Task.Run(AcceptAsync);
    }

    public int Port { get; }

    public string Address => "127.0.0.1:" + Port;

    public ConcurrentQueue<byte[]> Captured { get; } = new();

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        while (_clients.TryTake(out TcpClient? client))
        {
            client.Dispose();
        }

        try
        {
            await _accept.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }

        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient downstream;
            try
            {
                downstream = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            var upstream = new TcpClient();
            try
            {
                await upstream.ConnectAsync(_upstream, _stop.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                downstream.Dispose();
                upstream.Dispose();
                continue;
            }

            _clients.Add(downstream);
            _clients.Add(upstream);
            _ = RelayAsync(downstream, upstream);
            _ = RelayAsync(upstream, downstream);
        }
    }

    private async Task RelayAsync(TcpClient source, TcpClient destination)
    {
        var buffer = new byte[8192];
        try
        {
            using NetworkStream from = source.GetStream();
            using NetworkStream to = destination.GetStream();
            while (!_stop.IsCancellationRequested)
            {
                int read = await from.ReadAsync(buffer, _stop.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    return;
                }

                Captured.Enqueue(buffer.AsSpan(0, read).ToArray());
                await to.WriteAsync(buffer.AsMemory(0, read), _stop.Token).ConfigureAwait(false);
                await to.FlushAsync(_stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException or SocketException)
        {
        }
    }
}
