namespace CryBits.Content.Definitions.Tilesets;

/// <summary>Per-tile rendering and authoring flags stored in a map layer.</summary>
[Flags]
public enum TileFlags : byte
{
    /// <summary>No flags.</summary>
    None = 0,

    /// <summary>The tile is mirrored horizontally.</summary>
    FlipX = 1,

    /// <summary>The tile is mirrored vertically.</summary>
    FlipY = 2,

    /// <summary>The tile is rotated by 90 degrees.</summary>
    Rotate90 = 4,

    /// <summary>The tile is resolved by the autotile rules.</summary>
    Autotile = 8,

    /// <summary>The tile uses an animation frame sequence.</summary>
    Animated = 16,
}
