namespace CryBits.Content.Definitions;

/// <summary>
/// One autotile rule inside a <see cref="TilesetDefinition"/>.
/// </summary>
/// <remarks>
/// <para>
/// The rule maps a neighbour mask to a pattern slot. <see cref="Tiles"/> stores the tileset tile
/// indices in pattern-slot order: for <see cref="AutotileLayout.Sixteen"/> slot <c>n</c> is the
/// four-bit cardinal mask (north 1, east 2, south 4, west 8); for <see cref="AutotileLayout.Blob47"/>
/// slot <c>n</c> is the ascending canonical blob mask, from <c>0</c> to <c>255</c>.
/// </para>
/// <para>
/// The rule is deterministic data: no behavior, no I/O, and no mutable state. Resolution lives in
/// <see cref="AutotileRules"/> so the editor, compiler, and renderer share one implementation.
/// </para>
/// </remarks>
public sealed record AutotileDefinition
{
    private readonly System.Collections.Immutable.ImmutableArray<int> _tiles = [];

    /// <summary>The local name of the autotile, unique inside its tileset.</summary>
    public required string Name { get; init; }

    /// <summary>The neighbour layout the rule resolves.</summary>
    public required AutotileLayout Layout { get; init; }

    /// <summary>The tileset tile indices in pattern-slot order.</summary>
    public System.Collections.Immutable.ImmutableArray<int> Tiles
    {
        get => _tiles;
        init => _tiles = ContentArrays.Normalize(value);
    }

    /// <summary>Returns <see langword="true"/> when the layout is defined and <see cref="Tiles"/> has one entry per slot.</summary>
    public bool HasValidTileCount() =>
        AutotileRules.IsDefined(Layout) && Tiles.Length == AutotileRules.TileCount(Layout);

    /// <summary>Resolves a raw eight-neighbour mask to a tileset tile index.</summary>
    /// <param name="rawMask">The neighbour bits; see <see cref="AutotileNeighbors"/>.</param>
    /// <returns>The tileset tile index stored at the resolved pattern slot.</returns>
    /// <exception cref="InvalidOperationException">The rule has no valid tile table.</exception>
    public int ResolveTileIndex(byte rawMask)
    {
        if (!HasValidTileCount())
        {
            var reason = AutotileRules.IsDefined(Layout)
                ? FormattableString.Invariant(
                    $"does not define {AutotileRules.TileCount(Layout)} tiles for its {Layout} layout")
                : FormattableString.Invariant($"uses the undefined {Layout} layout");
            throw new InvalidOperationException(
                FormattableString.Invariant($"The autotile '{Name}' {reason}."));
        }

        return Tiles[AutotileRules.PatternIndex(Layout, rawMask)];
    }
}
