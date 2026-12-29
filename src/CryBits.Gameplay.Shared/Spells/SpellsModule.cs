using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Spells;

/// <summary>
/// The shared part of spells, registered like any game module. <see cref="Registration.RpgShared"/> adds it; its
/// components keep the engine's numbers there.
/// </summary>
public sealed class SpellsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<Spellbook>()
            .AddComponent<Casting>()
            .AddCommand<CastSpell>()
            .AddCommand<BindSpell>()
            .AddEvent<SpellEvent>();
    }
}
