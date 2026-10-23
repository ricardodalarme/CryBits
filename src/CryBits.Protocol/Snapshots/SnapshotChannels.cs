using CryBits.Protocol.Messages;

namespace CryBits.Protocol.Snapshots;

/// <summary>
/// Channel routing for keyframe control messages.
/// </summary>
/// <remarks>
/// <para>
/// The generated <see cref="MessageChannels"/> table is the authority on the
/// declared channel of a message id. The keyframe ids are reserved here ahead of
/// their schema declarations, so <see cref="Resolve"/> uses
/// <see cref="MessageChannels.Of"/> when the id is registered and a documented
/// fallback otherwise.
/// </para>
/// <para>
/// A keyframe request is small and ordered, so it belongs on
/// <see cref="MessageChannel.Control"/>. A response may carry a full zone
/// snapshot and therefore falls back to <see cref="MessageChannel.Bulk"/>.
/// </para>
/// <para>
/// Known limitation for W7-F: ids 9 and 10 are reserved here but are not declared
/// by <c>protocol/*.cbs</c> yet, so <see cref="MessageChannels.TryGet"/> rejects
/// them and <c>FrameCodec</c> cannot carry a
/// keyframe message. The fallbacks keep this package testable in the meantime;
/// W7-F must add the schema declarations before keyframes travel on a real frame.
/// </para>
/// </remarks>
public static class SnapshotChannels
{
    /// <summary>Stable message id reserved for a keyframe request.</summary>
    public const ushort KeyframeRequestMessageId = 9;

    /// <summary>Stable message id reserved for a keyframe response.</summary>
    public const ushort KeyframeResponseMessageId = 10;

    /// <summary>Channel a keyframe request is routed on.</summary>
    public static MessageChannel KeyframeRequest =>
        Resolve(KeyframeRequestMessageId, MessageChannel.Control);

    /// <summary>Channel a keyframe response is routed on.</summary>
    public static MessageChannel KeyframeResponse =>
        Resolve(KeyframeResponseMessageId, MessageChannel.Bulk);

    /// <summary>Resolves the declared channel of a message id.</summary>
    /// <param name="messageId">Stable wire id.</param>
    /// <param name="fallback">Channel used while the schema does not declare the id.</param>
    /// <returns>The schema-declared channel, or <paramref name="fallback"/>.</returns>
    public static MessageChannel Resolve(ushort messageId, MessageChannel fallback)
    {
        return MessageChannels.Of(messageId) ?? fallback;
    }
}
