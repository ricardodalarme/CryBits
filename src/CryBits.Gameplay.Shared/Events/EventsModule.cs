using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Spawning;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class EventsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<EventViews>()
            .AddComponent<HiddenNpcs>()
            .AddCommand<Interact>()
            .AddCommand<UseEvent>()
            .AddCommand<AnswerEvent>()
            .AddEvent<EventShown>();
    }
}
