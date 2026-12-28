using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using CryBits.Networking.Abstractions;
using LiteNetLib;

namespace CryBits.Networking.Udp;

/// <summary>
/// One LiteNetLib manager and the sessions of its peers. Events arrive on network threads and only
/// queue work.
/// </summary>
internal sealed class UdpHost : INetEventListener
{
    // 1 MiB split at the smallest packet size LiteNetLib uses.
    private const ushort MaxFragments = 2304;

    private readonly UdpTransportOptions _options;
    private readonly Action<UdpSession>? _accepted;
    private readonly ConcurrentDictionary<NetPeer, UdpSession> _sessions = new(ReferenceEqualityComparer.Instance);

    /// <param name="options">The transport settings.</param>
    /// <param name="accepted">Receives inbound sessions; <see langword="null"/> refuses them.</param>
    public UdpHost(UdpTransportOptions options, Action<UdpSession>? accepted = null)
    {
        _options = options;
        _accepted = accepted;
        Manager = new NetManager(this)
        {
            ChannelsCount = 5,
            UnsyncedEvents = true,
            UnsyncedDeliveryEvent = true,
            AutoRecycle = true,
            EnableStatistics = true,
            MtuDiscovery = true,
            MaxFragmentsCount = MaxFragments,
            DisconnectTimeout = (int)options.DisconnectTimeout.TotalMilliseconds,
        };
    }

    public NetManager Manager { get; }

    public IEnumerable<UdpSession> Sessions => _sessions.Values;

    public UdpSession Session(NetPeer peer) =>
        _sessions.GetOrAdd(peer, static (key, options) => new UdpSession(key, options), _options);

    public void OnConnectionRequest(ConnectionRequest request)
    {
        // A peer that has not shown its token yet gets a place beside the player slots, not one of them.
        var peers = _options.MaxSessions + _options.PendingLimit;
        if (_accepted is null || Manager.ConnectedPeersCount >= peers)
        {
            request.Reject();
            return;
        }

        request.AcceptIfKey(_options.ProtocolKey);
    }

    public void OnPeerConnected(NetPeer peer)
    {
        var session = Session(peer);
        session.Connected.TrySetResult();
        _accepted?.Invoke(session);
    }

    public void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo)
    {
        UdpSession? session;

        if (_accepted is null)
        {
            // A client keeps its one session, so a connect that is refused before ConnectAsync
            // looks it up still finds the failure.
            session = Session(peer);
        }
        else if (!_sessions.TryRemove(peer, out session))
        {
            return;
        }

        var reason = Reason(disconnectInfo);
        session.Complete(reason);
        session.Connected.TrySetException(
            new TransportException(
                new TransportError(
                    TransportErrorCode.Unsupported,
                    $"The connection to {peer.Address}:{peer.Port} failed: {disconnectInfo.Reason}."
                )
            )
        );
    }

    public void OnNetworkReceive(
        NetPeer peer,
        NetPacketReader reader,
        byte channelNumber,
        DeliveryMethod deliveryMethod
    )
    {
        // LiteNetLib still delivers data for a peer that is shutting down. Never create a session here.
        if (_sessions.TryGetValue(peer, out var session))
        {
            session.Received(reader, channelNumber, deliveryMethod);
        }
    }

    public void OnMessageDelivered(NetPeer peer, object userData)
    {
        if (_sessions.TryGetValue(peer, out var session))
        {
            session.Delivered(userData);
        }
    }

    public void OnNetworkError(IPEndPoint endPoint, SocketError socketError)
    {
        // A lasting failure reaches the session as a disconnect.
    }

    public void OnNetworkReceiveUnconnected(
        IPEndPoint remoteEndPoint,
        NetPacketReader reader,
        UnconnectedMessageType messageType
    ) { }

    public void OnNetworkLatencyUpdate(NetPeer peer, int latency) { }

    private static TransportCloseReason Reason(DisconnectInfo info)
    {
        if (info.Reason == DisconnectReason.Timeout)
        {
            return TransportCloseReason.Timeout;
        }

        if (info.Reason != DisconnectReason.RemoteConnectionClose)
        {
            return TransportCloseReason.NetworkError;
        }

        if (info.AdditionalData.AvailableBytes < 1)
        {
            return TransportCloseReason.Normal;
        }

        var reason = (TransportCloseReason)info.AdditionalData.GetByte();
        return Enum.IsDefined(reason) ? reason : TransportCloseReason.ProtocolError;
    }
}
