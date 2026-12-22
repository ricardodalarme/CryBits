using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;

namespace CryBits.Networking.Commands;

/// <summary>
/// Channel routing for the generated gameplay messages.
/// </summary>
/// <remarks>
/// The generated <see cref="MessageChannels"/> table is the authority. These
/// helpers exist so callers never hard-code a channel byte and so the keyframe
/// reservation stays consistent with W5-D's <see cref="SnapshotChannels"/>.
/// Commands travel reliable and ordered on <c>commands</c>; events travel
/// reliable and ordered on <c>control</c>; a keyframe request is small and
/// ordered (<c>control</c>) while a keyframe response may be a full zone
/// snapshot (<c>bulk</c>).
/// </remarks>
public static class GameplayChannels
{
    /// <summary>The declared channel of gameplay commands.</summary>
    public static MessageChannel Commands => MessageChannel.Commands;

    /// <summary>The declared channel of gameplay events.</summary>
    public static MessageChannel Events => MessageChannel.Control;

    /// <summary>The declared channel of a keyframe request.</summary>
    public static MessageChannel KeyframeRequest => SnapshotChannels.KeyframeRequest;

    /// <summary>The declared channel of a keyframe response.</summary>
    public static MessageChannel KeyframeResponse => SnapshotChannels.KeyframeResponse;

    /// <summary>Returns the generated channel of a command id.</summary>
    /// <param name="messageId">Stable wire id.</param>
    /// <returns>The declared channel.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The id is not a gameplay command.</exception>
    public static MessageChannel ForCommand(ushort messageId)
    {
        if (!GameplayCommandIds.IsCommand(messageId))
        {
            throw new ArgumentOutOfRangeException(nameof(messageId), messageId, "The id is not a gameplay command.");
        }

        return MessageChannels.Of(messageId)
            ?? throw new InvalidOperationException("The gameplay command id has no generated channel.");
    }

    /// <summary>Returns the generated channel of an event id.</summary>
    /// <param name="messageId">Stable wire id.</param>
    /// <returns>The declared channel.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The id is not a gameplay event.</exception>
    public static MessageChannel ForEvent(ushort messageId)
    {
        if (!GameplayEventIds.IsEvent(messageId))
        {
            throw new ArgumentOutOfRangeException(nameof(messageId), messageId, "The id is not a gameplay event.");
        }

        return MessageChannels.Of(messageId)
            ?? throw new InvalidOperationException("The gameplay event id has no generated channel.");
    }
}
