using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Rules;

/// <summary>What a death costs and where it leads, shared by the server and what the client says.</summary>
public static class DeathPenalty
{
    /// <summary>The share of the level's experience a death on a map takes, in percent.</summary>
    /// <param name="rules">The game's death rules.</param>
    /// <param name="map">The map the character died on.</param>
    /// <param name="level">The character's level.</param>
    public static int Percent(DeathRules rules, MapDefinition? map, int level)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return level < rules.ProtectedBelowLevel ? 0 : map?.Death.ExperiencePercent ?? rules.ExperiencePercent;
    }

    /// <summary>The experience a character has after losing a share of its current level.</summary>
    /// <param name="progression">The progression rules.</param>
    /// <param name="characterClass">The character's class, or <see langword="null"/>.</param>
    /// <param name="level">The character's level.</param>
    /// <param name="experience">The experience it has.</param>
    /// <param name="percent">The share of the level lost.</param>
    public static long ExperienceAfter(
        ProgressionRules progression,
        ClassDefinition? characterClass,
        int level,
        long experience,
        int percent
    )
    {
        var start = ExperienceCurve.ExperienceForLevel(progression, characterClass, level);
        var span = ExperienceCurve.ExperienceForLevel(progression, characterClass, level + 1) - start;
        if (percent <= 0 || span <= 0)
        {
            return experience;
        }

        var lost = (long)((Int128)span * Math.Min(percent, 100) / 100);
        return Math.Min(experience, Math.Max(start, experience - lost));
    }

    /// <summary>Where a character comes back: the death map's respawn place, or else the class start.</summary>
    /// <param name="map">The map the character died on.</param>
    /// <param name="characterClass">The character's class.</param>
    public static WarpTarget ReturnPlace(MapDefinition? map, ClassDefinition characterClass)
    {
        ArgumentNullException.ThrowIfNull(characterClass);
        return map?.Death.Respawn ?? ClassStart(characterClass);
    }

    /// <summary>
    /// The place recorded when a character died, with the way it faces there. An empty map is the class start.
    /// </summary>
    /// <param name="maps">The published maps.</param>
    /// <param name="characterClass">The character's class.</param>
    /// <param name="map">The recorded map.</param>
    /// <param name="tile">The recorded tile.</param>
    public static WarpTarget RecordedPlace(
        MapCatalog maps,
        ClassDefinition characterClass,
        MapId map,
        TilePosition tile
    )
    {
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(characterClass);

        var start = ClassStart(characterClass);
        if (map == default || (map == start.Map && tile == start.Position))
        {
            return start;
        }

        foreach (var content in maps.All)
        {
            if (content.Definition.Death.Respawn is { } respawn && respawn.Map == map && respawn.Position == tile)
            {
                return respawn;
            }
        }

        return new WarpTarget(map, tile, start.Facing);
    }

    private static WarpTarget ClassStart(ClassDefinition characterClass) =>
        new(characterClass.StartMap, characterClass.StartPosition, characterClass.StartDirection);
}
