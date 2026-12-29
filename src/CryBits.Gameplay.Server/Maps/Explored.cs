using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Maps;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>
/// What characters have explored of maps, kept with their variables so it is saved and moved with them.
/// </summary>
public static class Explored
{
    /// <summary>The start of the variable keys that hold it.</summary>
    public const string KeyPrefix = "sys.seen.";

    /// <summary>One chunk of a map as text, empty when nothing in it was explored.</summary>
    public static string Chunk(VariableStore variables, EntityKey character, MapId map, int chunkX, int chunkY)
    {
        ArgumentNullException.ThrowIfNull(variables);
        return variables.GetText(VariableScope.Character, character.Value, Key(map, chunkX, chunkY));
    }

    /// <summary>Whether a character has explored a tile.</summary>
    public static bool Has(VariableStore variables, EntityKey character, MapId map, TilePosition tile)
    {
        var x = ExploredCells.CellOf(tile.X);
        var y = ExploredCells.CellOf(tile.Y);
        return ExploredCells.IsSet(
            Chunk(variables, character, map, ExploredCells.ChunkOf(x), ExploredCells.ChunkOf(y)),
            ExploredCells.IndexOf(x, y)
        );
    }

    /// <summary>Uncovers the cells around a tile, inside the map.</summary>
    public static void Reveal(VariableStore variables, EntityKey character, MapId map, TileRect bounds, TilePosition at)
    {
        ArgumentNullException.ThrowIfNull(variables);
        const int Reach = ExploredCells.RevealTiles;
        var left = ExploredCells.CellOf(Math.Max(bounds.X, at.X - Reach));
        var right = ExploredCells.CellOf(Math.Min(bounds.X + bounds.Width - 1, at.X + Reach));
        var top = ExploredCells.CellOf(Math.Max(bounds.Y, at.Y - Reach));
        var bottom = ExploredCells.CellOf(Math.Min(bounds.Y + bounds.Height - 1, at.Y + Reach));
        Span<char> chunk = stackalloc char[ExploredCells.TextLength];
        for (var chunkY = ExploredCells.ChunkOf(top); chunkY <= ExploredCells.ChunkOf(bottom); chunkY++)
        {
            for (var chunkX = ExploredCells.ChunkOf(left); chunkX <= ExploredCells.ChunkOf(right); chunkX++)
            {
                var key = Key(map, chunkX, chunkY);
                var stored = variables.GetText(VariableScope.Character, character.Value, key);
                if (stored.Length == ExploredCells.TextLength)
                {
                    stored.CopyTo(chunk);
                }
                else
                {
                    chunk.Fill('0');
                }

                var changed = false;
                for (
                    var y = Math.Max(top, chunkY * ExploredCells.ChunkCells);
                    y <= Math.Min(bottom, ((chunkY + 1) * ExploredCells.ChunkCells) - 1);
                    y++
                )
                {
                    for (
                        var x = Math.Max(left, chunkX * ExploredCells.ChunkCells);
                        x <= Math.Min(right, ((chunkX + 1) * ExploredCells.ChunkCells) - 1);
                        x++
                    )
                    {
                        // A cell is uncovered when its middle is within reach, so the edge is round.
                        var dx = (x * ExploredCells.CellTiles) + (ExploredCells.CellTiles / 2) - at.X;
                        var dy = (y * ExploredCells.CellTiles) + (ExploredCells.CellTiles / 2) - at.Y;
                        if ((dx * dx) + (dy * dy) <= Reach * Reach)
                        {
                            changed |= ExploredCells.Set(chunk, ExploredCells.IndexOf(x, y));
                        }
                    }
                }

                if (changed)
                {
                    _ = variables.SetText(VariableScope.Character, character.Value, key, new string(chunk));
                }
            }
        }
    }

    private static string Key(MapId map, int chunkX, int chunkY) =>
        string.Create(CultureInfo.InvariantCulture, $"{KeyPrefix}{map.Value:N}.{Part(chunkX)}.{Part(chunkY)}");

    // A key holds no minus sign.
    private static string Part(int value) =>
        value < 0
            ? "m" + (-value).ToString(CultureInfo.InvariantCulture)
            : value.ToString(CultureInfo.InvariantCulture);
}
