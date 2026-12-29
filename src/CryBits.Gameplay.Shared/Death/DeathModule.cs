using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Death;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class DeathModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<DeathLocation>().AddComponent<RespawnLocation>().AddEvent<EntityDiedEvent>();
    }
}
