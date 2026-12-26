using CryBits.Contracts.Modules;

namespace CryBits.Contracts.Common;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class CommonModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game
            .AddEvent<CommandRejectedEvent>()
            .AddEvent<VisualCueEvent>();
    }
}
