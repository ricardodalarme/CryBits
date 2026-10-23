namespace CryBits.Content.Assets;

/// <summary>The kind of binary content an asset descriptor describes.</summary>
public enum AssetKind
{
    /// <summary>A single bitmap.</summary>
    Texture,

    /// <summary>A bitmap that contains multiple frames laid out in a grid.</summary>
    SpriteSheet,

    /// <summary>A multi-frame animation.</summary>
    Animation,

    /// <summary>A font that is rendered at runtime.</summary>
    Font,

    /// <summary>A short non-positional sound.</summary>
    Sound,

    /// <summary>A streamed music track.</summary>
    Music,

    /// <summary>A bitmap that packages user-interface elements.</summary>
    UiAtlas,
}
