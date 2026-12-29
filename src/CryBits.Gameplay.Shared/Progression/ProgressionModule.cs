using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Progression;

/// <summary>The shared part of this feature: the components, commands and events that cross the network.</summary>
public sealed class ProgressionModule : IGameModule
{
    private const ushort ProgressionNumber = 4;

    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<ProgressionState>("rpg.progression", ProgressionNumber)
            .AddComponent<PendingLevelReward>()
            .AddComponent<ShownLevel>()
            .AddCommand<AllocateStat>()
            .AddEvent<ExperienceAwardedEvent>()
            .AddEvent<LevelUpEvent>()
            .AddRefusal(CommandRejectionReason.RewardWaiting, "Make room in your bag to receive your level reward.");
    }
}
