using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Rendering.Views;

/// <summary>
/// The presentation view of an entity's renderable avatar.
/// </summary>
/// <remarks>
/// The view carries the fallback sprite asset plus the palette and body lookups a renderer needs, and
/// the chosen look identity. A default value is a blank avatar with <see cref="AssetId.Empty"/>, an
/// empty look and every lookup at zero, which a renderer can skip.
/// </remarks>
/// <param name="Sprite">The fallback sprite asset used to draw the avatar.</param>
/// <param name="Palette">The palette index applied to the sprite.</param>
/// <param name="Gender">The gender lookup index.</param>
/// <param name="Hair">The hair style lookup index.</param>
/// <param name="Body">The body style lookup index.</param>
/// <param name="Look">The chosen look definition identity, or empty for the fallback sprite.</param>
public readonly record struct AppearanceView(
    AssetId Sprite,
    int Palette,
    byte Gender,
    byte Hair,
    byte Body,
    ContentId<LookDefinition> Look = default
)
{
    /// <summary>The blank avatar used before appearance is replicated.</summary>
    public static readonly AppearanceView Blank = new(AssetId.Empty, 0, 0, 0, 0);

    /// <summary>Returns whether the view describes anything a renderer can draw.</summary>
    public bool HasSprite => !Sprite.IsEmpty || !Look.IsEmpty;

    /// <summary>Returns whether the view selects a layered look.</summary>
    public bool HasLook => !Look.IsEmpty;
}
