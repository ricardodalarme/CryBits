namespace CryBits.Networking.Commands;

/// <summary>
/// The complete gameplay wire-id map: keyframes, commands, and events.
/// </summary>
/// <remarks>
/// The ids come from the generated <c>MessageIds</c> registry through
/// <see cref="GameplayCommandIds"/> and <see cref="GameplayEventIds"/>. Callers
/// that only route a frame use <see cref="IsCommand"/> or
/// <see cref="IsEvent"/>; callers that need a typed id use one of the
/// <c>MessageId</c> overloads.
/// </remarks>
public static class GameplayMessageIds
{
    /// <summary>Wire id of a keyframe request.</summary>
    public const ushort KeyframeRequest = GameplayEventIds.KeyframeRequest;

    /// <summary>Wire id of a keyframe response.</summary>
    public const ushort KeyframeResponse = GameplayEventIds.KeyframeResponse;

    /// <summary>Wire id of the first gameplay command.</summary>
    public const ushort FirstCommand = GameplayCommandIds.First;

    /// <summary>Wire id of the last gameplay command.</summary>
    public const ushort LastCommand = GameplayCommandIds.Last;

    /// <summary>Wire id of the first gameplay event.</summary>
    public const ushort FirstEvent = GameplayEventIds.First;

    /// <summary>Wire id of the last gameplay event.</summary>
    public const ushort LastEvent = GameplayEventIds.Last;

    /// <summary>Returns whether an id is a gameplay command.</summary>
    /// <param name="messageId">Stable wire id.</param>
    /// <returns><see langword="true"/> for the command range.</returns>
    public static bool IsCommand(ushort messageId) => GameplayCommandIds.IsCommand(messageId);

    /// <summary>Returns whether an id is a gameplay event.</summary>
    /// <param name="messageId">Stable wire id.</param>
    /// <returns><see langword="true"/> for the event range.</returns>
    public static bool IsEvent(ushort messageId) => GameplayEventIds.IsEvent(messageId);

    /// <summary>Returns whether an id is a snapshot keyframe message.</summary>
    /// <param name="messageId">Stable wire id.</param>
    /// <returns><see langword="true"/> for ids <c>9</c> and <c>10</c>.</returns>
    public static bool IsKeyframe(ushort messageId) =>
        messageId == KeyframeRequest || messageId == KeyframeResponse;

    /// <summary>Returns the declared id of a command kind.</summary>
    /// <param name="kind">Command kind.</param>
    /// <returns>The stable wire id.</returns>
    public static ushort MessageId(GameplayCommandKind kind) => GameplayCommandIds.MessageId(kind);

    /// <summary>Returns the declared id of an event kind.</summary>
    /// <param name="kind">Event kind.</param>
    /// <returns>The stable wire id.</returns>
    public static ushort MessageId(GameplayEventKind kind) => GameplayEventIds.MessageId(kind);
}
