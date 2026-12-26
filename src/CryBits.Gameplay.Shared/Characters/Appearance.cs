using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Characters;

/// <summary>
/// The renderable avatar description of an entity.
/// </summary>
/// <remarks>
/// The component is pure presentation data: it carries the legacy sprite asset plus the palette and body
/// lookups a client needs to draw the entity, and the chosen look identity. When <see cref="Look"/> is
/// set the client composes the look's layers and any visible equipment from content; <see cref="Sprite"/>
/// remains the fallback for saves, NPCs and clients that cannot resolve the look. A default value is a
/// blank avatar with <see cref="AssetId.Empty"/>, an empty look and every lookup at zero, which a
/// renderer can skip.
/// </remarks>
/// <param name="Sprite">The fallback sprite asset used to draw the avatar.</param>
/// <param name="Palette">The palette index applied to the sprite.</param>
/// <param name="Gender">The gender lookup index.</param>
/// <param name="Hair">The hair style lookup index.</param>
/// <param name="Body">The body style lookup index.</param>
/// <param name="Look">The chosen look definition identity, or empty for the fallback sprite.</param>
public readonly record struct Appearance(
    AssetId Sprite,
    int Palette,
    byte Gender,
    byte Hair,
    byte Body,
    ContentId<LookDefinition> Look = default);
