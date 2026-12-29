using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Hotbar;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class HotbarModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<HotbarState>().AddCommand<UseHotbar>().AddCommand<BindHotbar>();
    }
}
