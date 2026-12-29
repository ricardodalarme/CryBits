using System.Globalization;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Maps;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>One note a player wrote on a map.</summary>
/// <param name="Position">Where it is.</param>
/// <param name="Text">What it says; it may be empty.</param>
public readonly record struct MapNote(WorldPosition Position, string Text);

/// <summary>
/// The notes players write on maps, stored in their own <see cref="MapNotesStore"/> save section.
/// </summary>
public static class MapNotes
{
    /// <summary>The notes a character has on a map.</summary>
    public static IEnumerable<MapNote> On(MapNotesStore notes, EntityKey character, MapId map)
    {
        ArgumentNullException.ThrowIfNull(notes);
        for (var slot = 0; slot < SetMapNote.MaxPerMap; slot++)
        {
            if (TryRead(notes, character, Key(map, slot), out var note))
            {
                yield return note;
            }
        }
    }

    /// <summary>Writes a note, replacing the one at the same place.</summary>
    /// <returns><see langword="false"/> when the map holds as many notes as it may.</returns>
    public static bool Add(MapNotesStore notes, EntityKey character, MapId map, WorldPosition at, string text)
    {
        ArgumentNullException.ThrowIfNull(notes);
        string? free = null;
        for (var slot = 0; slot < SetMapNote.MaxPerMap; slot++)
        {
            var key = Key(map, slot);
            if (!TryRead(notes, character, key, out var note))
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
            && notes.SetText(
                character.Value,
                free,
                string.Create(CultureInfo.InvariantCulture, $"{at.X} {at.Y} {Clean(text)}")
            );
    }

    /// <summary>Takes away the note at a place.</summary>
    /// <returns><see langword="false"/> when there is none there.</returns>
    public static bool Remove(MapNotesStore notes, EntityKey character, MapId map, WorldPosition at)
    {
        ArgumentNullException.ThrowIfNull(notes);
        for (var slot = 0; slot < SetMapNote.MaxPerMap; slot++)
        {
            var key = Key(map, slot);
            if (TryRead(notes, character, key, out var note) && note.Position == at)
            {
                notes.Remove(character.Value, key);
                return true;
            }
        }

        return false;
    }

    private static string Key(MapId map, int slot) =>
        string.Create(CultureInfo.InvariantCulture, $"{map.Value:N}.{slot}");

    // Line breaks and other controls would break the window that shows the note.
    private static string Clean(string text)
    {
        var clean = new string([.. (text ?? string.Empty).Where(static c => !char.IsControl(c))]).Trim();
        return clean.Length <= SetMapNote.MaxTextLength ? clean : clean[..SetMapNote.MaxTextLength];
    }

    private static bool TryRead(MapNotesStore notes, EntityKey character, string key, out MapNote note)
    {
        var parts = notes.GetText(character.Value, key).Split(' ', 3);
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
