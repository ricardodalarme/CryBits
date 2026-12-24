using CryBits.Content.Definitions;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using static CryBits.Rendering.ArtMath;

namespace CryBits.Rendering.Effects;

/// <summary>
/// Draws one visual effect at one moment. Where every particle is follows from the seed and the age
/// alone, so nothing is kept between frames, and the game and the editor draw the same effect.
/// </summary>
public static class VisualEffectField
{
    /// <summary>Appends the particles of an effect.</summary>
    /// <param name="into">The list being built.</param>
    /// <param name="effect">The effect.</param>
    /// <param name="seed">Makes two plays of an effect look different, and one play look the same everywhere.</param>
    /// <param name="ageMs">How long ago the effect started.</param>
    /// <param name="origin">Where the character was when the effect started.</param>
    /// <param name="now">Where the character is now.</param>
    /// <param name="pixel">The side of one art pixel in world units.</param>
    public static void Add(
        DrawListBuilder into,
        VisualEffectDefinition effect,
        uint seed,
        double ageMs,
        in VisualAnchors origin,
        in VisualAnchors now,
        int pixel)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixel, 1);

        for (var index = 0; index < effect.Particles.Length; index++)
        {
            var group = effect.Particles[index];
            AddGroup(into, group, Scramble(seed + (uint)(index * 7919)), ageMs, group.Follows ? now : origin, pixel);
        }
    }

    private static void AddGroup(
        DrawListBuilder into,
        VisualEffectParticles group,
        uint seed,
        double ageMs,
        in VisualAnchors anchors,
        int pixel)
    {
        var count = Math.Clamp(group.Count, 0, VisualEffectDefinition.MaxAliveParticles);
        var life = Math.Max(1, group.LifeMs);
        var anchor = anchors.At(group.Anchor);
        // One sort value for the whole group keeps equal pictures together, and in front of its character.
        var sort = anchors.Feet.Y + 1;
        for (var index = 0; index < count; index++)
        {
            var birth = group.StartMs + (group.EmitMs <= 0 ? 0 : (double)index * group.EmitMs / count);
            var age = ageMs - birth;
            if (age < 0 || age >= life)
            {
                continue;
            }

            var random = Scramble(seed + (uint)index);
            var angle = (group.Direction + ((Unit(ref random) - 0.5) * Math.Clamp(group.Spread, 0, 360))) * Math.PI / 180;
            var speed = group.Speed * (0.5 + (Unit(ref random) * 0.5));
            var radius = Math.Sqrt(Unit(ref random)) * group.AreaRadius;
            var around = Unit(ref random) * Math.Tau;
            var seconds = age / 1000;
            var x = group.OffsetX + (Math.Cos(around) * radius) + (Math.Cos(angle) * speed * seconds);
            var y = group.OffsetY + (Math.Sin(around) * radius) + (Math.Sin(angle) * speed * seconds)
                + (0.5 * group.Gravity * seconds * seconds);

            var t = age / life;
            var size = Math.Max(1, (int)Math.Round(group.SizeStart + ((group.SizeEnd - group.SizeStart) * t)));
            var color = Blend(group.ColorStart, group.ColorEnd, t);
            if (color.A == 0)
            {
                continue;
            }

            var side = size * pixel;
            var rect = new RectF(
                Snap(anchor.X + (long)((x * pixel) - (side / 2.0)), pixel),
                Snap(anchor.Y + (long)((y * pixel) - (side / 2.0)), pixel),
                side,
                side);
            if (group.Picture is { } picture)
            {
                into.Add(new DrawSprite(picture, rect, null, SceneLayers.Characters, sort, color, SpriteFlip.None));
            }
            else
            {
                into.Add(new DrawQuad(rect, color, SceneLayers.Characters, sort));
            }
        }
    }

    private static Rgba Blend(LookTint from, LookTint to, double t)
    {
        static byte Mix(byte a, byte b, double t) => (byte)Math.Round(a + ((b - a) * t));
        return new Rgba(Mix(from.R, to.R, t), Mix(from.G, to.G, t), Mix(from.B, to.B, t), Mix(from.A, to.A, t));
    }

    private static double Unit(ref uint random)
    {
        random = Scramble(random);
        return random % 100_000 / 100_000.0;
    }
}
