using CryBits.Networking.Messages;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Channel routing for keyframe control messages.
/// </summary>
/// <remarks>
/// <para>
/// The generated <see cref="MessageChannels"/> table is the authority on the
/// declared channel of a message id. The keyframe ids name the same message ids
/// declared in <see cref="MessageIds"/>, so <see cref="Resolve"/> uses
/// <see cref="MessageChannels.Of"/> when the id is registered and a documented
/// fallback otherwise.
/// </para>
/// <para>
/// A keyframe request is small and ordered, so it belongs on
/// <see cref="MessageChannel.Control"/>. A response may carry a full zone
/// snapshot and therefore falls back to <see cref="MessageChannel.Bulk"/>.
/// </para>
/// <para>
/// Both ids are declared by <see cref="MessageIds"/>: <c>9</c> on the control
/// channel and <c>10</c> on the bulk channel. The generated
/// <see cref="MessageChannels"/> entry is therefore authoritative; the fallbacks
/// only keep the resolver total if a future message list removes or renames an
/// id.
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
    /// <param name="fallback">Channel used while the message list does not declare the id.</param>
    /// <returns>The declared channel, or <paramref name="fallback"/>.</returns>
    public static MessageChannel Resolve(ushort messageId, MessageChannel fallback)
    {
        return MessageChannels.Of(messageId) ?? fallback;
    }
}
