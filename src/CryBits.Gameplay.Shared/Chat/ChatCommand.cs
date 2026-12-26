using CryBits.Contracts.Common;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Chat;

/// <summary>
/// A request to send a chat message on one channel.
/// </summary>
/// <remarks>
/// <para>
/// The chat system applies rate limits, filters, and channel permissions; a client may not select
/// <see cref="ChatChannel.System"/>, which is reserved for server notices. The contract accepts the
/// channel so server-authored notices can use the same type, and gameplay rejects a client-sent
/// <see cref="ChatChannel.System"/> with
/// <see cref="CommandRejectionReason.Unauthorized"/> through a
/// <see cref="CryBits.Contracts.Common.CommandRejectedEvent"/>.
/// </para>
/// <para>
/// Chat text is capped at 256 UTF-8 bytes by <see cref="FixedString256"/>, never at 256 characters:
/// <see cref="FixedString256.From"/> truncates on a byte boundary without splitting a multi-byte
/// sequence, so a multi-byte message holds fewer characters than the byte cap. The name is bounded by
/// <see cref="FixedString64"/>, so the command carries no managed string.
/// </para>
/// <para>
/// <see cref="TargetName"/> is only meaningful for <see cref="ChatChannel.Private"/>.
/// </para>
/// </remarks>
public readonly record struct ChatCommand
{
    /// <summary>Creates a chat request.</summary>
    /// <param name="actor">The entity that sends the message.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="channel">The channel to send on.</param>
    /// <param name="message">The message text; must not be empty or only whitespace.</param>
    /// <param name="targetName">The recipient name for a private message, otherwise empty.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero (with
    /// <see cref="CommandRejectionReason.InvalidSequence"/>), <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, <paramref name="channel"/> is not a defined
    /// <see cref="ChatChannel"/> (both with <see cref="CommandRejectionReason.OutOfRange"/>), or
    /// <paramref name="message"/> is empty or only whitespace (with
    /// <see cref="CommandRejectionReason.InvalidMessage"/>).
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
        CommandGuard.NonBlank(message, nameof(message));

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
