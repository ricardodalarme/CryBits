using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// A request to send a chat message on one channel.
/// </summary>
/// <remarks>
/// <para>
/// The chat system applies rate limits, filters, and channel permissions; a client may not select
/// <see cref="ChatChannel.System"/>, which is reserved for server notices.
/// </para>
/// <para>
/// <see cref="TargetName"/> is only meaningful for <see cref="ChatChannel.Private"/>. The text is
/// bounded by <see cref="FixedString256"/> and the name by <see cref="FixedString64"/>, so the command
/// carries no managed string.
/// </para>
/// </remarks>
public readonly record struct ChatCommand
{
    /// <summary>Creates a chat request.</summary>
    /// <param name="actor">The entity that sends the message.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="channel">The channel to send on.</param>
    /// <param name="message">The message text; must not be empty.</param>
    /// <param name="targetName">The recipient name for a private message, otherwise empty.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, <paramref name="channel"/> is not a defined
    /// <see cref="ChatChannel"/>, or <paramref name="message"/> is empty.
    /// </exception>
    public ChatCommand(
        EntityHandle actor,
        uint sequence,
        ChatChannel channel,
        FixedString256 message,
        FixedString64 targetName)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Defined(channel, nameof(channel));

        if (message.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(nameof(message), message, "A chat message must not be empty.");
        }

        Actor = actor;
        Sequence = sequence;
        Channel = channel;
        Message = message;
        TargetName = targetName;
    }

    /// <summary>Gets the entity that sends the message.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the channel to send on.</summary>
    public ChatChannel Channel { get; }

    /// <summary>Gets the message text.</summary>
    public FixedString256 Message { get; }

    /// <summary>Gets the recipient name for a private message, otherwise empty.</summary>
    public FixedString64 TargetName { get; }
}
