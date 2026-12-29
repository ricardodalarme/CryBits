namespace CryBits.Gameplay.Shared.Maps;

/// <summary>
/// The shape of what a character has explored of a map: square cells of a few tiles, anchored to tile zero so
/// a map that changes size keeps them, held in square chunks of one bit per cell written as hex text.
/// </summary>
public static class ExploredCells
{
    /// <summary>The side of a cell, in tiles.</summary>
    public const int CellTiles = 4;

    /// <summary>The side of a chunk, in cells.</summary>
    public const int ChunkCells = 32;

    /// <summary>How far around a character the map is uncovered, in tiles.</summary>
    public const int RevealTiles = 10;

    /// <summary>The characters of one chunk's text: one per four cells.</summary>
    public const int TextLength = ChunkCells * ChunkCells / 4;

    private const string Hex = "0123456789abcdef";

    /// <summary>The cell a tile is in.</summary>
    public static int CellOf(int tile) => FloorDivide(tile, CellTiles);

    /// <summary>The chunk a cell is in, along one axis.</summary>
    public static int ChunkOf(int cell) => FloorDivide(cell, ChunkCells);

    /// <summary>Where a cell's bit is within its chunk.</summary>
    public static int IndexOf(int cellX, int cellY) => (Wrap(cellY) * ChunkCells) + Wrap(cellX);

    /// <summary>Whether a bit is set in a chunk's text; empty text has none set.</summary>
    public static bool IsSet(string? chunk, int index) =>
        chunk is { Length: TextLength } && (Nibble(chunk[index / 4]) & (1 << (index % 4))) != 0;

    /// <summary>Sets a bit in a chunk's text.</summary>
    /// <param name="chunk">A buffer of <see cref="TextLength"/> hex characters.</param>
    /// <param name="index">The bit.</param>
    /// <returns><see langword="true"/> when it was not set before.</returns>
    public static bool Set(Span<char> chunk, int index)
    {
        var before = Nibble(chunk[index / 4]);
        var after = before | (1 << (index % 4));
        chunk[index / 4] = Hex[after];
        return after != before;
    }

    private static int Nibble(char digit) =>
        digit switch
        {
            >= '0' and <= '9' => digit - '0',
            >= 'a' and <= 'f' => digit - 'a' + 10,
            _ => 0,
        };

    private static int FloorDivide(int value, int by) => (value / by) - (value % by < 0 ? 1 : 0);

    private static int Wrap(int cell) => cell - (ChunkOf(cell) * ChunkCells);
}
