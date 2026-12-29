using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Quests;

/// <summary>The shared part of quests: the quest log component.</summary>
public sealed class QuestsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<QuestLog>();
    }
}
