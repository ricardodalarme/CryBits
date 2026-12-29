using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Progression;

/// <summary>A player's level, as other players see it.</summary>
/// <param name="Level">The character level.</param>
[Component("rpg.shown_level", SeenBy = Audience.Everyone, EveryPlayer = true)]
public readonly record struct ShownLevel(int Level);
