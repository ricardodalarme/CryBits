using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Professions;

/// <summary>A fact for one player: they reached a new level of a profession.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Profession">The profession.</param>
/// <param name="Level">The new level.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.profession_level")]
public readonly partial record struct ProfessionLevelEvent(
    EntityHandle Entity,
    ContentId<ProfessionDefinition> Profession,
    int Level,
    Tick Tick
);

/// <summary>The shared part of this feature: the events that cross the network.</summary>
public sealed class ProfessionModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<ProfessionBook>()
            .AddEvent<ProfessionLevelEvent>()
            .AddRefusal(CommandRejectionReason.ProfessionTooLow, "Your profession level is too low for that.");
    }
}
