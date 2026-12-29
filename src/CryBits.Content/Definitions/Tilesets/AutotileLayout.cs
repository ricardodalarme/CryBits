namespace CryBits.Content.Definitions.Tilesets;

/// <summary>
/// The neighbour layout an <see cref="AutotileDefinition"/> resolves.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Sixteen"/> matches the four orthogonal neighbours (north, east, south, west). Each bit is
/// present when the neighbour belongs to the same autotile, so the four bits address 16 pattern slots.
/// </para>
/// <para>
/// <see cref="Blob47"/> matches all eight neighbours and folds the 256 raw masks into the 47 canonical
/// shapes: a diagonal only matters when both of its adjacent orthogonal neighbours are present. This is
/// the standard blob autotile layout.
/// </para>
/// </remarks>
public enum AutotileLayout : byte
{
    /// <summary>Four orthogonal neighbours, 16 pattern slots.</summary>
    Sixteen = 0,

    /// <summary>Eight neighbours reduced to the 47 canonical blob shapes.</summary>
    Blob47 = 1,
}
