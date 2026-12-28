using CryBits.Networking.Messages;

namespace CryBits.Networking.Framing;

/// <summary>The fixed header shared by stream and datagram frames.</summary>
/// <param name="PayloadLength">Payload byte count. For datagrams this is implied by the datagram boundary.</param>
/// <param name="MessageId">Stable generated message id.</param>
/// <param name="Flags">Transport flags; see <see cref="FrameFlags"/>.</param>
/// <param name="Channel">Logical channel the frame belongs to.</param>
/// <param name="Sequence">Per-channel monotonic sequence number.</param>
/// <param name="Crc32C">CRC32C over the payload bytes only.</param>
/// <remarks>
/// The header is little-endian. TLS protects the header; the checksum exists to
/// catch implementation errors and content-cache corruption, not to authenticate.
/// </remarks>
public readonly record struct FrameHeader(
    uint PayloadLength,
    ushort MessageId,
    FrameFlags Flags,
    MessageChannel Channel,
    uint Sequence,
    uint Crc32C
);
