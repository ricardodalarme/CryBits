using CryBits.Core.Math;
using CryBits.Editor.Ui.Dialogs.Picking;

namespace CryBits.Editor.Panels.Maps;

// Choosing cells by clicking them.
public sealed partial class MapEditorViewModel
{
    /// <summary>Chooses where a player who dies here comes back.</summary>
    public AsyncRelayCommand PickReturnPointCommand =>
        field ??= new AsyncRelayCommand(() =>
            Dialogs is { } dialogs ? Rules.PickReturnTileAsync(dialogs) : Task.CompletedTask
        );

    /// <summary>Chooses where the selected spawn stands at night.</summary>
    public AsyncRelayCommand PickNightTileCommand => field ??= new AsyncRelayCommand(PickNightTileAsync);

    private async Task PickNightTileAsync()
    {
        if (Dialogs is not { } dialogs || Draft.Map is not { } map)
        {
            return;
        }

        var written = Spot.SelectedNightTile.Split(',');
        var current =
            written.Length == 2 && int.TryParse(written[0], out var x) && int.TryParse(written[1], out var y)
                ? new TilePosition(x, y)
                : new TilePosition(map.Definition.Bounds.X, map.Definition.Bounds.Y);
        if (await dialogs.PickTileAsync(map.Definition.Id, current).ConfigureAwait(true) is { } picked)
        {
            // A night tile is on the same map.
            if (picked.Map == map.Definition.Id)
            {
                Spot.SelectedNightTile = FormattableString.Invariant($"{picked.Tile.X},{picked.Tile.Y}");
            }
        }
    }
}
