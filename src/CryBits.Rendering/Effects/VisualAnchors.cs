using CryBits.Content.Definitions;
using CryBits.Core.Math;

namespace CryBits.Rendering.Effects;

/// <summary>The places of one character a visual effect can sit on, in world units.</summary>
/// <param name="Feet">The ground the character stands on.</param>
/// <param name="Center">The middle of the body.</param>
/// <param name="Head">The top of the head.</param>
public readonly record struct VisualAnchors(WorldPosition Feet, WorldPosition Center, WorldPosition Head)
{
    /// <summary>The anchors of a character whose feet are at <paramref name="feet"/>.</summary>
    /// <param name="feet">The ground the character stands on.</param>
    /// <param name="height">How tall the character is drawn, in world units.</param>
    public static VisualAnchors Standing(WorldPosition feet, int height) => new(
        feet,
        new WorldPosition(feet.X, feet.Y - (height / 2)),
        new WorldPosition(feet.X, feet.Y - height));

    /// <summary>The place a part is anchored to.</summary>
    public WorldPosition At(VisualEffectAnchor anchor) => anchor switch
    {
        VisualEffectAnchor.Feet => Feet,
        VisualEffectAnchor.Head => Head,
        _ => Center,
    };
}
