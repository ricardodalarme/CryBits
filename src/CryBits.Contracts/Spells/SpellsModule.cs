using CryBits.Contracts.Modules;

namespace CryBits.Contracts.Spells;

/// <summary>
/// The shared part of spells, registered like any game module. <see cref="RpgShared"/> adds it; its
/// components keep the engine's numbers there.
/// </summary>
public sealed class SpellsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddCommand<CastSpell>().AddCommand<BindSpell>().AddEvent<SpellEvent>();
    }
}
