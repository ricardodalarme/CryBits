using CryBits.Contracts.Modules;

namespace CryBits.Contracts.Effects;

/// <summary>The shared part of this feature: the events that cross the network.</summary>
public sealed class EffectsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddEvent<VisualCueEvent>();
    }
}
