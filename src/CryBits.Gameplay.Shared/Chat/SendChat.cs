using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;

namespace CryBits.Gameplay.Shared.Chat;

/// <summary>One chat line.</summary>
/// <param name="Channel">The channel.</param>
/// <param name="Message">The message.</param>
/// <param name="TargetName">The target name.</param>
[Command("rpg.chat")]
public readonly partial record struct SendChat(ChatChannel Channel, string Message, string TargetName) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        // A client never writes the system channel.
        if (Channel == ChatChannel.System)
        {
            throw new CommandValidationException(
                CommandRejectionReason.Unauthorized,
                "The system chat channel is written by the server only."
            );
        }

        CommandGuard.Defined(Channel, nameof(Channel));
        CommandGuard.NonBlank(FixedString256.From(Message), nameof(Message));
    }
}
