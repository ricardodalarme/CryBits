using CryBits.Networking.Abstractions;
using LiteNetLib;

namespace CryBits.Networking.Tests;

/// <summary>Peers that connect to a listener and never start the token handshake, as a hostile one would.</summary>
internal sealed class RawPeers : IDisposable
{
    private readonly List<NetManager> _managers = [];
    private readonly List<NetPeer> _peers = [];
    private int _connected;
    private int _disconnected;

    public RawPeers(TransportAddress address, string protocolKey, int count)
    {
        for (var index = 0; index < count; index++)
        {
            var listener = new EventBasedNetListener();
            listener.PeerConnectedEvent += _ => Interlocked.Increment(ref _connected);
            listener.PeerDisconnectedEvent += (_, _) => Interlocked.Increment(ref _disconnected);
            var manager = new NetManager(listener) { ChannelsCount = 5, UnsyncedEvents = true };
            Assert.True(manager.Start());
            _managers.Add(manager);
            _peers.Add(manager.Connect(address.Host, address.Port, protocolKey));
        }
    }

    public int Connected => Volatile.Read(ref _connected);

    public int Disconnected => Volatile.Read(ref _disconnected);

    public void Send(byte[] payload) =>
        _peers[0].Send(payload, (byte)ChannelKind.Bulk, DeliveryMethod.ReliableOrdered);

    public void Dispose()
    {
        foreach (NetManager manager in _managers)
        {
            manager.Stop();
        }
    }
}
