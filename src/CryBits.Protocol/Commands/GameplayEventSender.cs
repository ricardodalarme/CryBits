using System.Buffers;
using CryBits.Protocol.Errors;
using CryBits.Protocol.Framing;
using CryBits.Protocol.Messages;

namespace CryBits.Protocol.Commands;

/// <summary>Classifies why a gameplay message could not be encoded.</summary>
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

    /// <summary>The id is not declared, or is declared on a channel the message family must not use.</summary>
    ChannelMismatch = 5,
}

/// <summary>A structured, non-throwing gameplay payload failure.</summary>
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
/// Encodes generated gameplay events and keyframe messages into wire payloads.
/// </summary>
/// <remarks>
/// <para>
/// This type is payload-only. It owns no sequence counter and writes no frame:
/// the server session owns the single per-channel <see cref="FrameSequence"/>
/// and frames the payload through <c>ISessionFrames</c>, so control, event, and
/// replication traffic cannot drift onto independent sequence lanes. The caller
/// reads the generated message id from <see cref="GameplayEventIds"/> or
/// <see cref="GameplayMessageIds"/> and frames the returned bytes with
/// <see cref="FrameCodec"/>.
/// </para>
/// <para>
/// Nothing here knows the wire layout: the payload comes from the generated
/// <see cref="MessageRegistry"/>. Typed simulation events are mapped onto these
/// generated payloads by the server composition layer, because
/// <c>CryBits.Protocol</c> may not reference <c>CryBits.Simulation.Contracts</c>.
/// The generated payload carries only session-scoped aliases and the
/// authoritative tick.
/// </para>
/// </remarks>
public sealed class GameplayEventSender
{
    /// <summary>The shared, stateless encoder instance.</summary>
    public static GameplayEventSender Instance { get; } = new();

    /// <summary>Encodes one generated gameplay event payload.</summary>
    /// <param name="kind">Event kind.</param>
    /// <param name="payload">Generated event payload for <paramref name="kind"/>.</param>
    /// <param name="payloadBytes">Encoded payload bytes on success.</param>
    /// <param name="error">Structured failure on failure.</param>
    /// <returns><see langword="true"/> when the payload encoded.</returns>
    /// <remarks>
    /// An undefined <paramref name="kind"/> is reported as
    /// <see cref="GameplayEventSendErrorCode.UnknownMessageId"/> instead of
    /// throwing. A missing generated channel declaration is never replaced by a
    /// fallback; it is reported as
    /// <see cref="GameplayEventSendErrorCode.ChannelMismatch"/>.
    /// </remarks>
    public bool TryEncode(
        GameplayEventKind kind,
        object payload,
        out ReadOnlyMemory<byte> payloadBytes,
        out GameplayEventSendError error)
    {
        if (!Enum.IsDefined(kind))
        {
            return Fail(
                GameplayEventSendErrorCode.UnknownMessageId,
                "The event kind is not declared by the gameplay schema.",
                out payloadBytes,
                out error);
        }

        return TryEncode(GameplayEventIds.MessageId(kind), payload, GameplayEventChannel.Event, out payloadBytes, out error);
    }

    /// <summary>Encodes one generated keyframe request or response payload.</summary>
    /// <param name="messageId">Keyframe message id (<c>9</c> or <c>10</c>).</param>
    /// <param name="payload">Generated keyframe payload.</param>
    /// <param name="payloadBytes">Encoded payload bytes on success.</param>
    /// <param name="error">Structured failure on failure.</param>
    /// <returns><see langword="true"/> when the payload encoded.</returns>
    public bool TryEncodeKeyframe(
        ushort messageId,
        object payload,
        out ReadOnlyMemory<byte> payloadBytes,
        out GameplayEventSendError error)
    {
        return TryEncode(messageId, payload, GameplayEventChannel.Keyframe, out payloadBytes, out error);
    }

    private bool TryEncode(
        ushort messageId,
        object payload,
        GameplayEventChannel channelKind,
        out ReadOnlyMemory<byte> payloadBytes,
        out GameplayEventSendError error)
    {
        payloadBytes = ReadOnlyMemory<byte>.Empty;

        bool known = channelKind == GameplayEventChannel.Event
            ? GameplayEventIds.IsEvent(messageId)
            : messageId == GameplayEventIds.KeyframeRequest || messageId == GameplayEventIds.KeyframeResponse;

        if (!known)
        {
            return Fail(
                GameplayEventSendErrorCode.UnknownMessageId,
                "Message id " + messageId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " is not a gameplay event or a keyframe message.",
                out payloadBytes,
                out error);
        }

        MessageChannel? declared = MessageChannels.Of(messageId);
        if (declared is not { } channel)
        {
            return Fail(
                GameplayEventSendErrorCode.ChannelMismatch,
                "Message id " + messageId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " has no generated channel declaration.",
                out payloadBytes,
                out error);
        }

        bool allowed = channelKind == GameplayEventChannel.Event
            ? channel is MessageChannel.Control or MessageChannel.Commands
            : channel is MessageChannel.Control or MessageChannel.Bulk;

        if (!allowed)
        {
            return Fail(
                GameplayEventSendErrorCode.ChannelMismatch,
                "Message id " + messageId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " is declared on " + channel + ".",
                out payloadBytes,
                out error);
        }

        var payloadBuffer = new ArrayBufferWriter<byte>(64);
        try
        {
            if (!MessageRegistry.TryWrite(messageId, payload, payloadBuffer))
            {
                return Fail(
                    GameplayEventSendErrorCode.WrongPayloadType,
                    "The payload is not the generated type declared for message id "
                        + messageId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".",
                    out payloadBytes,
                    out error);
            }
        }
        catch (ProtocolEncodeException exception)
        {
            return Fail(GameplayEventSendErrorCode.EncodeFailed, exception.Message, out payloadBytes, out error);
        }

        ReadOnlyMemory<byte> bytes = payloadBuffer.WrittenMemory;
        if (bytes.Length > FrameCodec.GetMaxPayloadLength(channel))
        {
            return Fail(
                GameplayEventSendErrorCode.PayloadTooLarge,
                "The payload carries " + bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " byte(s); the " + channel + " channel allows "
                    + FrameCodec.GetMaxPayloadLength(channel).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".",
                out payloadBytes,
                out error);
        }

        payloadBytes = bytes;
        error = default;
        return true;
    }

    private static bool Fail(
        GameplayEventSendErrorCode code,
        string detail,
        out ReadOnlyMemory<byte> payloadBytes,
        out GameplayEventSendError error)
    {
        payloadBytes = ReadOnlyMemory<byte>.Empty;
        error = new GameplayEventSendError(code, detail);
        return false;
    }

    private enum GameplayEventChannel : byte
    {
        Event = 0,
        Keyframe = 1,
    }
}
