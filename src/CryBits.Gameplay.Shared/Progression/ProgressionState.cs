using CryBits.Gameplay.Shared.Characters;
namespace CryBits.Gameplay.Shared.Progression;

/// <summary>
/// The experience, level, and allocated attributes of an entity.
/// </summary>
/// <remarks>
/// Attributes are stored as allocated points instead of derived values, so a content change re-derives
/// stats deterministically. A default value is a level-zero entity with no experience and no points,
/// which no system can mistake for a leveled character.
/// </remarks>
/// <param name="Experience">The accumulated experience points.</param>
/// <param name="Level">The current level.</param>
/// <param name="StatPoints">The unspent attribute points.</param>
/// <param name="Strength">The points allocated to strength.</param>
/// <param name="Endurance">The points allocated to endurance.</param>
/// <param name="Intelligence">The points allocated to intelligence.</param>
/// <param name="Agility">The points allocated to agility.</param>
/// <param name="Will">The points allocated to will.</param>
/// <param name="CustomStats">
/// The allocated points of every content-defined stat, by catalog index; all zero when the game defines
/// none or the character has spent nothing on them.
/// </param>
public readonly record struct ProgressionState(
    long Experience,
    int Level,
    int StatPoints,
    int Strength,
    int Endurance,
    int Intelligence,
    int Agility,
    int Will,
    StatValues CustomStats = default);
