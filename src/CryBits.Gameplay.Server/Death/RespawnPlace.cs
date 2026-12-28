using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Variables;

namespace CryBits.Gameplay.Server.Death;

/// <summary>
/// Where a character chose to return after dying, such as at a respawn shrine. Stored with the character's
/// variables so it survives logout, zone transfers and server restarts.
/// </summary>
public static class RespawnPlace
{
    private const string MapKey = "sys.respawn_map";
    private const string XKey = "sys.respawn_x";
    private const string YKey = "sys.respawn_y";

    /// <summary>Remembers where a character returns after dying, replacing any earlier place.</summary>
    public static bool Record(VariableStore variables, EntityKey character, MapId map, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(variables);
        return variables.SetText(VariableScope.Character, character.Value, MapKey, map.Value.ToString("D"))
            && variables.SetNumber(VariableScope.Character, character.Value, XKey, tile.X)
            && variables.SetNumber(VariableScope.Character, character.Value, YKey, tile.Y);
    }

    /// <summary>Reads the character's saved respawn place, when one was recorded.</summary>
    public static bool TryGet(VariableStore variables, EntityKey character, out MapId map, out TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(variables);
        if (
            !Guid.TryParse(variables.GetText(VariableScope.Character, character.Value, MapKey), out var id)
            || id == Guid.Empty
        )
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

    /// <summary>Clears any saved respawn place so the character returns to its class start again.</summary>
    public static void Forget(VariableStore variables, EntityKey character)
    {
        ArgumentNullException.ThrowIfNull(variables);
        _ = variables.SetText(VariableScope.Character, character.Value, MapKey, string.Empty);
    }
}
