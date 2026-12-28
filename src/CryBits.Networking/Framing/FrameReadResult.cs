using System.Buffers;

namespace CryBits.Networking.Framing;

/// <summary>Outcome of decoding one frame.</summary>
/// <param name="Success"><see langword="true"/> when a complete, valid frame was decoded.</param>
/// <param name="Header">Decoded header; the default value on failure.</param>
/// <param name="Payload">A view over the payload bytes; empty on failure.</param>
/// <param name="Error">Structured failure, or <see langword="null"/> on success.</param>
public readonly record struct FrameReadResult(
    bool Success,
    FrameHeader Header,
    ReadOnlySequence<byte> Payload,
    FrameError? Error
)
{
    /// <summary>
    /// Header and payload bytes consumed by the decode. Zero on failure.
    /// </summary>
    public long BytesConsumed { get; init; }
}
