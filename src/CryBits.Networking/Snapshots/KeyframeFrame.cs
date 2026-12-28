using System.Buffers;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Snapshots;

/// <summary>Writes and reads the payload of a keyframe response.</summary>
/// <remarks>
/// A response must still fit one reliable frame after its 24-byte header, so the
/// effective keyframe payload is <see cref="MaxKeyframeBytes"/>
/// (<see cref="FrameCodec.MaxPayloadLength"/> minus <see cref="ResponseHeaderSize"/>).
/// The bytes are the generated <see cref="KeyframeResponse"/> message.
/// </remarks>
public static class KeyframeFrame
{
    /// <summary>
    /// Size of the fixed part of an encoded response in bytes: the zone id (16), the
    /// snapshot sequence (4) and the payload length (4).
    /// </summary>
    public const int ResponseHeaderSize = 24;

    /// <summary>
    /// Largest keyframe payload a response may carry: the reliable-frame payload
    /// limit minus the response header (<see cref="FrameCodec.MaxPayloadLength"/>
    /// - <see cref="ResponseHeaderSize"/>).
    /// </summary>
    public const int MaxKeyframeBytes = FrameCodec.MaxPayloadLength - ResponseHeaderSize;

    /// <summary>The bytes of a response, when they can be written and fit the bulk channel.</summary>
    public static bool TryEncode(KeyframeResponse response, out ReadOnlyMemory<byte> payload)
    {
        var buffer = new ArrayBufferWriter<byte>(64);
        payload = ReadOnlyMemory<byte>.Empty;
        try
        {
            if (
                !MessageRegistry.TryWrite(MessageIds.KeyframeResponse, response, buffer)
                || !MessageRegistry.TryGetChannel(MessageIds.KeyframeResponse, out var channel)
                || buffer.WrittenCount > FrameCodec.GetMaxPayloadLength(channel)
            )
            {
                return false;
            }
        }
        catch (ProtocolEncodeException)
        {
            return false;
        }

        payload = buffer.WrittenMemory;
        return true;
    }

    /// <summary>Reads a keyframe response. Never throws for malformed input.</summary>
    /// <param name="payload">Response bytes, exactly as encoded.</param>
    /// <param name="response">The decoded response when this returns <see langword="true"/>.</param>
    /// <returns>
    /// <see langword="false"/> when the bytes are not a complete response or the payload
    /// exceeds <see cref="MaxKeyframeBytes"/>.
    /// </returns>
    public static bool TryDecode(ReadOnlySpan<byte> payload, out KeyframeResponse response)
    {
        response = default;
        if (
            payload.Length > FrameCodec.MaxPayloadLength
            || !MessageRegistry.TryRead(MessageIds.KeyframeResponse, payload, out var message)
            || message is not KeyframeResponse decoded
            || decoded.Payload.Length > MaxKeyframeBytes
        )
        {
            return false;
        }

        response = decoded;
        return true;
    }
}
