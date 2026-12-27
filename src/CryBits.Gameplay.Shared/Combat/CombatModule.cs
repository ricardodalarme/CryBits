using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Combat;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class CombatModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game
            .AddCommand<Attack>()
            .AddEvent<DamageDealtEvent>()
            .AddEvent<SwungEvent>();
    }
}
