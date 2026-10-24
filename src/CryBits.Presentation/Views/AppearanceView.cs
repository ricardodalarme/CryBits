using CryBits.Core.Ids;

namespace CryBits.Presentation.Views;

/// <summary>
/// The presentation view of an entity's renderable avatar.
/// </summary>
/// <remarks>
/// The view carries the sprite asset plus the palette and body lookups a renderer needs. A default
/// value is a blank avatar with <see cref="AssetId.Empty"/> and every lookup at zero, which a
/// renderer can skip.
/// </remarks>
/// <param name="Sprite">The sprite asset used to draw the avatar.</param>
/// <param name="Palette">The palette index applied to the sprite.</param>
/// <param name="Gender">The gender lookup index.</param>
/// <param name="Hair">The hair style lookup index.</param>
/// <param name="Body">The body style lookup index.</param>
public readonly record struct AppearanceView(
    AssetId Sprite,
    int Palette,
    byte Gender,
    byte Hair,
    byte Body)
{
    /// <summary>The blank avatar used before appearance is replicated.</summary>
    public static readonly AppearanceView Blank = new(AssetId.Empty, 0, 0, 0, 0);

    /// <summary>Returns whether the view describes anything a renderer can draw.</summary>
    public bool HasSprite => !Sprite.IsEmpty;
}
