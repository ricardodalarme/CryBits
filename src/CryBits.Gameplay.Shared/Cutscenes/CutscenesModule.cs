using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Cutscenes;

/// <summary>The shared part of this feature: what crosses the network.</summary>
public sealed class CutscenesModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<CutsceneWatch>().AddCommand<SkipCutscene>();
    }
}
