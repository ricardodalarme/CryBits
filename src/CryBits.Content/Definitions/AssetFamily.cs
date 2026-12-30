namespace CryBits.Content.Definitions;

/// <summary>The files an asset member takes, so that the editor offers no others.</summary>
public enum AssetFamily
{
    /// <summary>Any file.</summary>
    Any,

    /// <summary>A picture: a texture, a sprite sheet, an animation or an interface atlas.</summary>
    Image,

    /// <summary>A sound or a piece of music.</summary>
    Audio,
}
