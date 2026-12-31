using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Effects;

/// <summary>Everything about a preview apart from the effect and the moment.</summary>
/// <param name="PlayAs">How it plays.</param>
/// <param name="OnSelf">Whether it happens to the character that does it, with no one else involved.</param>
/// <param name="Facing">Which way that character faces; the other one stands that way.</param>
/// <param name="Background">What is behind.</param>
/// <param name="ReduceFlashing">Whether the player asked for less flashing.</param>
public sealed record EffectSceneOptions(
    EffectPlayAs PlayAs = EffectPlayAs.Once,
    bool OnSelf = false,
    Direction Facing = Direction.Right,
    EffectBackground Background = EffectBackground.Day,
    bool ReduceFlashing = false
);
