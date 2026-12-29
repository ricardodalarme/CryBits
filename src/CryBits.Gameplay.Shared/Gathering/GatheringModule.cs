using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Gathering;

/// <summary>The shared part of this feature: the events that cross the network.</summary>
public sealed class GatheringModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<GatheringJob>()
            .AddComponent<GatheringNode>()
            .AddEvent<GatheredEvent>()
            .AddRefusal(CommandRejectionReason.SpotEmpty, "There is nothing left here yet.")
            .AddRefusal(CommandRejectionReason.SpotInUse, "Someone else is using that.");
    }
}
