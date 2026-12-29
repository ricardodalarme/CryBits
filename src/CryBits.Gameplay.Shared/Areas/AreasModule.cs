using CryBits.Contracts.Commands;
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
            .AddEvent<AreaEffectEvent>()
            .AddRefusal(
                CommandRejectionReason.TrapLimit,
                "You have already placed as many traps of that kind as you can."
            );
        game.AddEntityKind<AreaView>(EntityKind.Area, typeof(Position));
    }
}
