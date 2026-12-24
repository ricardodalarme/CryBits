using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Animations;

/// <summary>A new sheet made of single pictures.</summary>
public sealed partial class AnimationsViewModel
{
    /// <summary>Puts the chosen files together into a sheet of the open game.</summary>
    public Func<IReadOnlyList<string>, Task>? ImportPictures { get; init; }

    /// <summary>Shows a sheet that was just made, and what was made up for it.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="notes">What the maker should know.</param>
    public void Choose(AssetId sheet, IReadOnlyList<string> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        if (_sheets.FirstOrDefault(entry => entry.Id == sheet) is { } entry)
        {
            SelectedSheet = entry;
            Status = string.Join(' ', [$"Made {entry.Name}. Its animations are ready.", .. notes]);
        }
    }
}
