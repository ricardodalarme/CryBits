using System.Buffers;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Networking.Snapshots;

/// <summary>Writes the payload of a keyframe response.</summary>
public static class KeyframeFrame
{
    /// <summary>The bytes of a response, when they can be written and fit the bulk channel.</summary>
    public static bool TryEncode(KeyframeResponse response, out ReadOnlyMemory<byte> payload)
    {
        var buffer = new ArrayBufferWriter<byte>(64);
        payload = ReadOnlyMemory<byte>.Empty;
        try
        {
            if (
                !MessageRegistry.TryWrite(MessageIds.KeyframeResponse, response, buffer)
                || buffer.WrittenCount > FrameCodec.GetMaxPayloadLength(SnapshotChannels.KeyframeResponse)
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
}
