using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;

namespace CryBits.Gameplay.Shared.Areas;

/// <summary>The shared part of ground areas: the events that cross the network.</summary>
public sealed class AreasModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<AreaState>()
            .AddComponent<AreaContact>()
            .AddComponent<AreaView>()
            .AddComponent<AreaFriends>()
            .AddEvent<AreaSpawnedEvent>()
            .AddEvent<AreaEffectEvent>();
        game.AddEntityKind<AreaView>(EntityKind.Area, typeof(Position));
    }
}
