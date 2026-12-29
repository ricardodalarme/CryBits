using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Summons;

/// <summary>The shared part of summons: the events that cross the network.</summary>
public sealed class SummonsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<SummonState>()
            .AddEvent<SummonSpawnedEvent>()
            .AddEvent<SummonEndedEvent>()
            .AddRefusal(
                CommandRejectionReason.SummonLimit,
                "You already have as many summons of that kind as you can."
            );
    }
}
