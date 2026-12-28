using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Variables;

namespace CryBits.Gameplay.Server.Death;

/// <summary>
/// Where a character last died, kept until the character walks back there. It is stored with the character's
/// variables, so it is saved, loaded and moved between zones with them.
/// </summary>
public static class DeathPlace
{
    /// <summary>How close, in tiles, a living character has to come for the place to be forgotten.</summary>
    public const int ReachTiles = 2;

    private const string MapKey = "sys.death_map";
    private const string XKey = "sys.death_x";
    private const string YKey = "sys.death_y";

    /// <summary>Remembers where a character died, replacing any earlier place.</summary>
    public static void Record(VariableStore variables, EntityKey character, MapId map, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(variables);
        _ = variables.SetText(VariableScope.Character, character.Value, MapKey, map.Value.ToString("D"));
        _ = variables.SetNumber(VariableScope.Character, character.Value, XKey, tile.X);
        _ = variables.SetNumber(VariableScope.Character, character.Value, YKey, tile.Y);
    }

    /// <summary>The place a character died and has not walked back to.</summary>
    public static bool TryGet(VariableStore variables, EntityKey character, out MapId map, out TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(variables);
        if (!Guid.TryParse(variables.GetText(VariableScope.Character, character.Value, MapKey), out var id))
        {
            map = default;
            tile = default;
            return false;
        }

        map = new MapId(id);
        tile = new TilePosition(
            (int)variables.GetCharacterNumber(character, XKey),
            (int)variables.GetCharacterNumber(character, YKey)
        );
        return true;
    }

    /// <summary>Forgets the place.</summary>
    public static void Forget(VariableStore variables, EntityKey character)
    {
        ArgumentNullException.ThrowIfNull(variables);
        _ = variables.SetText(VariableScope.Character, character.Value, MapKey, string.Empty);
    }
}
