using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Maps;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>One note a player wrote on a map.</summary>
/// <param name="Position">Where it is.</param>
/// <param name="Text">What it says; it may be empty.</param>
public readonly record struct MapNote(WorldPosition Position, string Text);

/// <summary>
/// The notes players write on maps. They are kept with the character's variables, so they are saved, loaded
/// and moved between zones with the character.
/// </summary>
public static class MapNotes
{
    /// <summary>The start of the variable keys that hold them.</summary>
    public const string KeyPrefix = "sys.note.";

    /// <summary>The notes a character has on a map.</summary>
    public static IEnumerable<MapNote> On(VariableStore variables, EntityKey character, MapId map)
    {
        ArgumentNullException.ThrowIfNull(variables);
        for (var slot = 0; slot < SetMapNote.MaxPerMap; slot++)
        {
            if (TryRead(variables, character, Key(map, slot), out var note))
            {
                yield return note;
            }
        }
    }

    /// <summary>Writes a note, replacing the one at the same place.</summary>
    /// <returns><see langword="false"/> when the map holds as many notes as it may.</returns>
    public static bool Add(VariableStore variables, EntityKey character, MapId map, WorldPosition at, string text)
    {
        ArgumentNullException.ThrowIfNull(variables);
        string? free = null;
        for (var slot = 0; slot < SetMapNote.MaxPerMap; slot++)
        {
            var key = Key(map, slot);
            if (!TryRead(variables, character, key, out var note))
            {
                free ??= key;
            }
            else if (note.Position == at)
            {
                free = key;
                break;
            }
        }

        return free is not null
            && variables.SetText(
                VariableScope.Character,
                character.Value,
                free,
                string.Create(CultureInfo.InvariantCulture, $"{at.X} {at.Y} {Clean(text)}")
            );
    }

    /// <summary>Takes away the note at a place.</summary>
    /// <returns><see langword="false"/> when there is none there.</returns>
    public static bool Remove(VariableStore variables, EntityKey character, MapId map, WorldPosition at)
    {
        ArgumentNullException.ThrowIfNull(variables);
        for (var slot = 0; slot < SetMapNote.MaxPerMap; slot++)
        {
            var key = Key(map, slot);
            if (TryRead(variables, character, key, out var note) && note.Position == at)
            {
                _ = variables.SetText(VariableScope.Character, character.Value, key, string.Empty);
                return true;
            }
        }

        return false;
    }

    private static string Key(MapId map, int slot) =>
        string.Create(CultureInfo.InvariantCulture, $"{KeyPrefix}{map.Value:N}.{slot}");

    // Line breaks and other controls would break the window that shows the note.
    private static string Clean(string text)
    {
        var clean = new string([.. (text ?? string.Empty).Where(static c => !char.IsControl(c))]).Trim();
        return clean.Length <= SetMapNote.MaxTextLength ? clean : clean[..SetMapNote.MaxTextLength];
    }

    private static bool TryRead(VariableStore variables, EntityKey character, string key, out MapNote note)
    {
        var parts = variables.GetText(VariableScope.Character, character.Value, key).Split(' ', 3);
        if (
            parts.Length == 3
            && int.TryParse(parts[0], CultureInfo.InvariantCulture, out var x)
            && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var y)
        )
        {
            note = new MapNote(new WorldPosition(x, y), parts[2]);
            return true;
        }

        note = default;
        return false;
    }
}
