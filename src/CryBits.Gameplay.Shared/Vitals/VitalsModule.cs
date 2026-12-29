using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Vitals;

/// <summary>The shared part of vitals: health, mana, stamina and custom vitals.</summary>
public sealed class VitalsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<VitalPools>().AddComponent<CustomVitals>();
    }
}
