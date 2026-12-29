using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Social;

/// <summary>The shared part of gestures and profiles: the commands and events that cross the network.</summary>
public sealed class SocialModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<ProfileCard>()
            .AddCommand<UseEmote>()
            .AddCommand<InspectPlayer>()
            .AddCommand<SetProfile>()
            .AddEvent<InspectionNotice>()
            .AddRefusal(CommandRejectionReason.GestureLocked, "You have not earned that gesture yet.");
    }
}
