using System.Globalization;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Ui.Dialogs.Picking;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>Choosing the map cell of a row by clicking it.</summary>
internal sealed partial class ListFieldViewModel
{
    public async Task PickTileAsync(int row)
    {
        int Find(Func<string, bool> matches)
        {
            for (var column = 0; column < Columns.Count; column++)
            {
                if (matches(Columns[column].Name))
                {
                    return column;
                }
            }

            return -1;
        }

        var x = Find(TileColumns.IsX);
        var y = Find(TileColumns.IsY);
        var map = Find(static name => name == TileColumns.Map);
        if (_context.Dialogs() is not { } dialogs || x < 0 || y < 0 || row >= Count)
        {
            return;
        }

        var values = _value.Rows[row].Values;
        var current =
            map >= 0 && Guid.TryParse((values[map] as ReferenceChoice)?.Id, out var id) ? new MapId(id) : default;
        var tile = new TilePosition(
            Convert.ToInt32(values[x] ?? 0, CultureInfo.InvariantCulture),
            Convert.ToInt32(values[y] ?? 0, CultureInfo.InvariantCulture)
        );
        if (await dialogs.PickTileAsync(current, tile).ConfigureAwait(true) is not { } picked || row >= Count)
        {
            return;
        }

        var rows = Copy();
        rows[row].Values[x] = picked.Tile.X;
        rows[row].Values[y] = picked.Tile.Y;
        if (map >= 0)
        {
            var key = picked.Map.Value.ToString("D");
            rows[row].Values[map] = Columns[map].Choices?.FirstOrDefault(choice => choice.Id == key) ?? values[map];
        }

        Commit(rows);
    }
}
