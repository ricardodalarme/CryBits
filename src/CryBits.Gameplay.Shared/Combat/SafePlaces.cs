using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Rules;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Combat;

/// <summary>Where players are sheltered from each other, as both the server and the game window read it.</summary>
public static class SafePlaces
{
    /// <summary>Whether a position is safe: on a safe map or inside one of its safe areas.</summary>
    /// <param name="map">The map of the position.</param>
    /// <param name="position">Where to look.</param>
    public static bool Contains(MapDefinition map, WorldPosition position)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (map.FightRule == MapFightRule.Safe)
        {
            return true;
        }

        foreach (var area in map.Areas)
        {
            if (area.Kind == MapAreaKind.Safe && area.Rect.Contains(position))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether players can fight on a map at all, outside its safe areas.</summary>
    /// <param name="map">The map.</param>
    /// <param name="rules">The game's fair play rules.</param>
    public static bool AllowsFighting(MapDefinition map, FairPlayRules rules)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(rules);
        return map.FightRule switch
        {
            MapFightRule.Free => true,
            MapFightRule.Safe => false,
            _ => rules.PlayersCanFight,
        };
    }
}
