using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;

namespace CryBits.Gameplay.Shared.Movement;

/// <summary>The shared part of movement: position and motion components.</summary>
public sealed class MovementModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<Position>("rpg.position", ComponentId.Position)
            .AddComponent<MovementState>("rpg.movement", ComponentId.Movement);
    }
}
