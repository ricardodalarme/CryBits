using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Maps;

/// <summary>The shared part of maps: transfers, area contact, map notes and exploration.</summary>
public sealed class MapsModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<ZoneTransfer>()
            .AddComponent<MapAreaContact>()
            .AddCommand<SetMapNote>()
            .AddEvent<MapMarks>()
            .AddEvent<MapExplored>();
    }
}
