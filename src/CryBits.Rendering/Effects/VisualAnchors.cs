using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Rendering.Effects;

/// <summary>The places of one character a visual effect can sit on, in world units.</summary>
/// <param name="Feet">The ground the character stands on.</param>
/// <param name="Center">The middle of the body.</param>
/// <param name="Head">The top of the head.</param>
public readonly record struct VisualAnchors(WorldPosition Feet, WorldPosition Center, WorldPosition Head)
{
    /// <summary>Which way the character faces, in degrees clockwise from facing right.</summary>
    public int Angle { get; init; }

    /// <summary>The anchors of a character whose feet are at <paramref name="feet"/>.</summary>
    /// <param name="feet">The ground the character stands on.</param>
    /// <param name="height">How tall the character is drawn, in world units.</param>
    public static VisualAnchors Standing(WorldPosition feet, int height) =>
        new(feet, new WorldPosition(feet.X, feet.Y - (height / 2)), new WorldPosition(feet.X, feet.Y - height));

    /// <summary>The <see cref="Angle"/> of a facing.</summary>
    /// <param name="facing">The facing; none counts as right.</param>
    public static int AngleOf(Direction facing) =>
        facing switch
        {
            Direction.Down => 90,
            Direction.Left => 180,
            Direction.Up => 270,
            _ => 0,
        };

    /// <summary>The place a part is anchored to.</summary>
    public WorldPosition At(VisualEffectAnchor anchor) =>
        anchor switch
        {
            VisualEffectAnchor.Feet => Feet,
            VisualEffectAnchor.Head => Head,
            _ => Center,
        };
}

/// <summary>The one who did what a visual effect shows: where a beam starts.</summary>
/// <param name="Origin">Where they were when the effect started.</param>
/// <param name="Now">Where they are now.</param>
public readonly record struct VisualSource(VisualAnchors Origin, VisualAnchors Now);

/// <summary>How an effect that lasts is played: over and over until it stops.</summary>
/// <param name="StopMs">
/// The age it stopped at, after which nothing new starts; <see cref="double.PositiveInfinity"/> while it lasts.
/// </param>
/// <param name="DriftX">How far right its place moves every millisecond, in world units.</param>
/// <param name="DriftY">How far down its place moves every millisecond, in world units.</param>
public readonly record struct VisualRepeat(double StopMs, double DriftX = 0, double DriftY = 0);

/// <summary>Names one lasting effect, so it is told apart from one frame to the next.</summary>
/// <param name="Owner">The character it belongs to.</param>
/// <param name="Cause">What keeps it going, such as a status or a spell.</param>
/// <param name="Serial">Tells apart two of the same cause.</param>
public readonly record struct VisualHoldKey(EntityKey Owner, Guid Cause, long Serial = 0);
