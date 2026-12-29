using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;

namespace CryBits.Gameplay.Shared.Characters;

/// <summary>The shared part of characters: identity, look, name style and text values.</summary>
public sealed class CharactersModule : IGameModule
{
    private const ushort AppearanceNumber = 3;

    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<Appearance>("rpg.appearance", AppearanceNumber)
            .AddComponent<PlayerProfile>()
            .AddComponent<NameStyle>()
            .AddComponent<TextValues>();
        game.AddEntityKind<PlayerProfile>(
            EntityKind.Player,
            typeof(Position),
            typeof(MovementState),
            typeof(Appearance)
        );
        game.AddEntityKind<Appearance>(EntityKind.Effect, typeof(Position), typeof(Appearance));
    }
}
