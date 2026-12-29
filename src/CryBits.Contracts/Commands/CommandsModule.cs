using CryBits.Contracts.Modules;

namespace CryBits.Contracts.Commands;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class CommandsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddEvent<CommandRejectedEvent>()
            .AddRefusal(CommandRejectionReason.OutOfRangeTarget, "Too far away.")
            .AddRefusal(CommandRejectionReason.NotVisible, "You cannot see that.")
            .AddRefusal(CommandRejectionReason.OutOfRange, "That slot is not there.")
            .AddRefusal(CommandRejectionReason.InvalidState, "You cannot do that now.")
            .AddRefusal(CommandRejectionReason.OnCooldown, "Wait a moment before doing that again.")
            .AddRefusal(CommandRejectionReason.RateLimited, "Too fast. Wait a moment.")
            .AddRefusal(CommandRejectionReason.Unauthorized, "You cannot do that.")
            .AddRefusal(CommandRejectionReason.UnknownTarget, "That is no longer there.")
            .AddRefusal(CommandRejectionReason.Busy, "Someone else is using it.")
            .AddRefusal(CommandRejectionReason.InvalidMessage, "That was not understood. /help lists the commands.")
            .AddRefusal(CommandRejectionReason.Occupied, "You are doing something else now.");
    }
}
