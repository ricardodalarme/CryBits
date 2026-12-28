using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Areas;

/// <summary>The shared part of ground areas: the events that cross the network.</summary>
public sealed class AreasModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddEvent<AreaSpawnedEvent>().AddEvent<AreaEffectEvent>();
    }
}
