namespace CryBits.Net.Quic;

/// <summary>
/// What the platform's <see cref="System.Net.Quic"/> implementation can offer this transport.
/// </summary>
public static class QuicTransportCapabilities
{
    /// <summary>
    /// Whether the runtime exposes the MsQuic datagram API.
    /// </summary>
    /// <remarks>
    /// <see cref="System.Net.Quic"/> in .NET 11 supports streams only. The snapshot channel is specified
    /// over QUIC datagrams, so snapshot sends report
    /// <see cref="Abstractions.TransportErrorCode.Unsupported"/> until the runtime exposes them. The
    /// transport does not emulate datagrams over streams: that would add reliable, ordered delivery
    /// where the protocol requires an unreliable boundary.
    /// </remarks>
    public static bool SupportsDatagrams => false;

    /// <summary>The structured reason a snapshot datagram send is unavailable.</summary>
    public const string DatagramsUnavailableReason =
        "System.Net.Quic does not expose QUIC datagrams in .NET 11; the snapshot channel cannot send datagrams.";
}
