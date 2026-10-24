using CryBits.Net.Abstractions;

namespace CryBits.Net.Quic;

/// <summary>
/// What the platform's <see cref="System.Net.Quic"/> implementation can offer this transport.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="System.Net.Quic"/> in .NET 11 supports streams only. It exposes no datagram API, so the
/// transport does not advertise one: <see cref="SupportsDatagrams"/> and
/// <see cref="SupportsUnreliableSnapshots"/> are both <see langword="false"/>, and
/// <see cref="QuicTransportOptions.EnableDatagrams"/> is rejected at validation instead of being
/// silently accepted.
/// </para>
/// <para>
/// Snapshots are still delivered. They travel on a dedicated reliable ordered QUIC stream and are
/// coalesced in the sender, so only the newest pending snapshot survives. The transport does not
/// emulate an unreliable boundary: it changes the policy from "drop with packet loss" to "newest state
/// wins", and reports that change through <see cref="Capabilities"/> so a runtime can adapt.
/// </para>
/// </remarks>
public static class QuicTransportCapabilities
{
    /// <summary>Whether the runtime exposes the MsQuic datagram API.</summary>
    public static bool SupportsDatagrams => false;

    /// <summary>Whether snapshot payloads may be sent with an unreliable delivery mode.</summary>
    public static bool SupportsUnreliableSnapshots => false;

    /// <summary>The capability set this transport reports on every session.</summary>
    public static TransportCapabilities Capabilities => TransportCapabilities.ReliableSnapshots;

    /// <summary>The structured reason a snapshot datagram send is unavailable.</summary>
    public const string DatagramsUnavailableReason =
        "System.Net.Quic does not expose QUIC datagrams in .NET 11; snapshot datagrams cannot be sent.";

    /// <summary>The structured reason an unreliable snapshot send is unavailable.</summary>
    public const string UnreliableSnapshotsUnavailableReason =
        "System.Net.Quic does not expose QUIC datagrams in .NET 11, so the Snapshots channel cannot drop " +
        "payloads. Send snapshots with DeliveryMode.ReliableOrdered; the transport coalesces them so a slow " +
        "peer receives only the newest pending snapshot.";

    /// <summary>The delivery policy the transport applies to the snapshot channel.</summary>
    public const string SnapshotDeliveryPolicy =
        "Snapshots travel on one reliable ordered QUIC stream with at most one pending payload; a newer " +
        "snapshot replaces the pending one, and replaced payloads are counted in ConnectionMetrics.SnapshotsCoalesced.";
}
