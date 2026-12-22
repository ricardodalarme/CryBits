namespace CryBits.Editors.Modules.Tilesets;

/// <summary>The pixel dimensions of an image.</summary>
/// <param name="Width">The pixel width.</param>
/// <param name="Height">The pixel height.</param>
public readonly record struct ImageSize(int Width, int Height)
{
    /// <summary>The empty size.</summary>
    public static readonly ImageSize Empty = new(0, 0);
}
