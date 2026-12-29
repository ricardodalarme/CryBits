using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Chat;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class ChatModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<Emote>()
            .AddCommand<SendChat>()
            .AddEvent<ChatLine>()
            .AddRefusal(CommandRejectionReason.Muted, "You are muted and cannot chat.");
    }
}
