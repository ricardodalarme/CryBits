using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class EventsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game
            .AddCommand<Interact>()
            .AddCommand<UseEvent>()
            .AddCommand<AnswerEvent>()
            .AddEvent<EventShown>();
    }
}
