using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The renderable avatar description of an entity.
/// </summary>
/// <remarks>
/// The component is pure presentation data: it carries the sprite asset plus the palette and body
/// lookups a client needs to draw the entity. A default value is a blank avatar with
/// <see cref="AssetId.Empty"/> and every lookup at zero, which a renderer can skip.
/// </remarks>
/// <param name="Sprite">The sprite asset used to draw the avatar.</param>
/// <param name="Palette">The palette index applied to the sprite.</param>
/// <param name="Gender">The gender lookup index.</param>
/// <param name="Hair">The hair style lookup index.</param>
/// <param name="Body">The body style lookup index.</param>
public readonly record struct Appearance(
    AssetId Sprite,
    int Palette,
    byte Gender,
    byte Hair,
    byte Body);
