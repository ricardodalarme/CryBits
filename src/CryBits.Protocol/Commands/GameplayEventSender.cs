using System.Buffers;
using CryBits.Protocol.Errors;
using CryBits.Protocol.Framing;
using CryBits.Protocol.Messages;

namespace CryBits.Protocol.Commands;

/// <summary>Classifies why a gameplay message could not be framed.</summary>
public enum GameplayEventSendErrorCode : byte
{
    /// <summary>No failure occurred.</summary>
    None = 0,

    /// <summary>The id is neither a gameplay event nor a declared keyframe message.</summary>
    UnknownMessageId = 1,

    /// <summary>The payload is not the generated type the id declares.</summary>
    WrongPayloadType = 2,

    /// <summary>The generated encoder rejected a value.</summary>
    EncodeFailed = 3,

    /// <summary>The payload is larger than the destination channel allows.</summary>
    PayloadTooLarge = 4,

    /// <summary>The id is declared on a channel events must not use.</summary>
    ChannelMismatch = 5,
}

/// <summary>A structured, non-throwing gameplay frame failure.</summary>
/// <param name="Code">Failure classification.</param>
/// <param name="Detail">Deterministic, non-sensitive detail.</param>
public readonly record struct GameplayEventSendError(
    GameplayEventSendErrorCode Code,
    string Detail)
{
    /// <summary>Returns whether this value describes a failure.</summary>
    public bool IsError => Code != GameplayEventSendErrorCode.None;

    /// <inheritdoc />
    public override string ToString() => Code + ": " + Detail;
}

/// <summary>
/// Frames generated gameplay events and keyframe messages on their declared
/// channels.
/// </summary>
/// <remarks>
/// <para>
/// The sender owns one monotonic sequence per channel for one session. Events
/// are reliable and ordered on <c>control</c>; a keyframe request uses the
/// generated <c>control</c> declaration and a keyframe response uses the
/// generated <c>bulk</c> declaration. Nothing here knows the wire layout: the
/// payload comes from the generated <see cref="MessageRegistry"/> and the frame
/// comes from <see cref="FrameCodec"/>.
/// </para>
/// <para>
/// Typed simulation events are mapped onto these generated payloads by the
/// server composition layer, because <c>CryBits.Protocol</c> may not reference
/// <c>CryBits.Simulation.Contracts</c>. The generated payload carries only
/// session-scoped aliases and the authoritative tick.
/// </para>
/// </remarks>
public sealed class GameplayEventSender
{
    private readonly uint[] _sequences = new uint[4];

    /// <summary>Returns the next per-channel frame sequence without consuming it.</summary>
    /// <param name="channel">Channel to inspect.</param>
    /// <returns>The sequence the next frame on the channel will carry.</returns>
    public uint PeekSequence(MessageChannel channel)
    {
        int index = ChannelIndex(channel);
        return _sequences[index];
    }

    /// <summary>Frames one generated gameplay event.</summary>
    /// <param name="kind">Event kind.</param>
    /// <param name="payload">Generated event payload for <paramref name="kind"/>.</param>
    /// <param name="destination">Destination buffer writer.</param>
    /// <param name="header">Header of the written frame on success.</param>
    /// <param name="error">Structured failure on failure.</param>
    /// <returns><see langword="true"/> when the frame was written.</returns>
    public bool TryFrame(
        GameplayEventKind kind,
        object payload,
        IBufferWriter<byte> destination,
        out FrameHeader header,
        out GameplayEventSendError error)
    {
        return TryFrame(GameplayEventIds.MessageId(kind), payload, GameplayEventChannel.Event, destination, out header, out error);
    }

    /// <summary>Frames one generated keyframe request or response.</summary>
    /// <param name="messageId">Keyframe message id (<c>9</c> or <c>10</c>).</param>
    /// <param name="payload">Generated keyframe payload.</param>
    /// <param name="destination">Destination buffer writer.</param>
    /// <param name="header">Header of the written frame on success.</param>
    /// <param name="error">Structured failure on failure.</param>
    /// <returns><see langword="true"/> when the frame was written.</returns>
    public bool TryFrameKeyframe(
        ushort messageId,
        object payload,
        IBufferWriter<byte> destination,
        out FrameHeader header,
        out GameplayEventSendError error)
    {
        return TryFrame(messageId, payload, GameplayEventChannel.Keyframe, destination, out header, out error);
    }

    private bool TryFrame(
        ushort messageId,
        object payload,
        GameplayEventChannel channelKind,
        IBufferWriter<byte> destination,
        out FrameHeader header,
        out GameplayEventSendError error)
    {
        header = default;

        bool known = channelKind == GameplayEventChannel.Event
            ? GameplayEventIds.IsEvent(messageId)
            : messageId == GameplayEventIds.KeyframeRequest || messageId == GameplayEventIds.KeyframeResponse;

        if (!known)
        {
            error = new GameplayEventSendError(
                GameplayEventSendErrorCode.UnknownMessageId,
                "Message id " + messageId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " is not a gameplay event or a keyframe message.");
            return false;
        }

        MessageChannel channel = MessageChannels.Of(messageId) ?? MessageChannel.Control;
        bool allowed = channelKind == GameplayEventChannel.Event
            ? channel is MessageChannel.Control or MessageChannel.Commands
            : channel is MessageChannel.Control or MessageChannel.Bulk;

        if (!allowed)
        {
            error = new GameplayEventSendError(
                GameplayEventSendErrorCode.ChannelMismatch,
                "Message id " + messageId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " is declared on " + channel + ".");
            return false;
        }

        var payloadBuffer = new ArrayBufferWriter<byte>(64);
        try
        {
            if (!MessageRegistry.TryWrite(messageId, payload, payloadBuffer))
            {
                error = new GameplayEventSendError(
                    GameplayEventSendErrorCode.WrongPayloadType,
                    "The payload is not the generated type declared for message id "
                        + messageId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
                return false;
            }
        }
        catch (ProtocolEncodeException exception)
        {
            error = new GameplayEventSendError(GameplayEventSendErrorCode.EncodeFailed, exception.Message);
            return false;
        }

        ReadOnlyMemory<byte> payloadBytes = payloadBuffer.WrittenMemory;
        if (payloadBytes.Length > FrameCodec.GetMaxPayloadLength(channel))
        {
            error = new GameplayEventSendError(
                GameplayEventSendErrorCode.PayloadTooLarge,
                "The payload carries " + payloadBytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " byte(s); the " + channel + " channel allows "
                    + FrameCodec.GetMaxPayloadLength(channel).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
            return false;
        }

        uint sequence = NextSequence(channel);
        header = FrameCodec.CreateHeader(messageId, FrameFlags.None, channel, sequence, payloadBytes.Span);
        FrameCodec.Write(destination, header, payloadBytes.Span);
        error = default;
        return true;
    }

    private uint NextSequence(MessageChannel channel)
    {
        int index = ChannelIndex(channel);
        return _sequences[index]++;
    }

    private static int ChannelIndex(MessageChannel channel)
    {
        int index = (int)channel;
        return (uint)index < (uint)4 ? index : 0;
    }

    private enum GameplayEventChannel : byte
    {
        Event = 0,
        Keyframe = 1,
    }
}
