namespace CryBits.Content.Maps.Areas;

/// <summary>What a map changes about dying on it.</summary>
/// <param name="ExperiencePercent">The experience lost here instead of the game's rule, or <see langword="null"/>.</param>
/// <param name="Respawn">Where a player who died here comes back, or <see langword="null"/> for the class start.</param>
public readonly record struct MapDeathRule(int? ExperiencePercent = null, WarpTarget? Respawn = null);
