using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Math;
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
    /// <summary>Appends the pictures and particles of an effect.</summary>
    /// <param name="into">The list being built.</param>
    /// <param name="effect">The effect.</param>
    /// <param name="seed">Makes two plays of an effect look different, and one play look the same everywhere.</param>
    /// <param name="ageMs">How long ago the effect started.</param>
    /// <param name="origin">Where the character was when the effect started.</param>
    /// <param name="now">Where the character is now.</param>
    /// <param name="pixel">The side of one art pixel in world units.</param>
    /// <param name="assets">Gives the size of each picture; without it pictures are left out.</param>
    /// <param name="particleLimit">The most particles to draw.</param>
    /// <param name="thinning">Draws one particle in this many, for players who asked for fewer.</param>
    /// <param name="dimGlows">Whether glows are half as bright.</param>
    /// <param name="source">Where beams start; without it they are left out.</param>
    /// <param name="repeat">Set for an effect that lasts: it plays over and over until it is stopped.</param>
    /// <returns>How many particles were drawn.</returns>
    public static int Add(
        DrawListBuilder into,
        VisualEffectDefinition effect,
        uint seed,
        double ageMs,
        in VisualAnchors origin,
        in VisualAnchors now,
        int pixel,
        AssetCatalog? assets = null,
        int particleLimit = int.MaxValue,
        int thinning = 1,
        bool dimGlows = false,
        VisualSource? source = null,
        VisualRepeat? repeat = null
    )
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixel, 1);

        foreach (var picture in effect.Pictures)
        {
            var beam = picture.Follows ? source?.Now : source?.Origin;
            AddPicture(
                into,
                picture,
                ageMs,
                picture.Follows ? now : origin,
                beam,
                origin.Angle,
                pixel,
                assets,
                dimGlows,
                repeat
            );
        }

        var drawn = 0;
        for (var index = 0; index < effect.Particles.Length; index++)
        {
            var group = effect.Particles[index];
            drawn += AddGroup(
                into,
                group,
                Scramble(seed + (uint)(index * 7919)),
                ageMs,
                group.Follows ? now : origin,
                group.Follows ? source?.Now : source?.Origin,
                origin.Angle,
                pixel,
                particleLimit - drawn,
                Math.Max(1, thinning),
                dimGlows,
                repeat
            );
        }

        return drawn;
    }

    /// <summary>
    /// How far from its character an effect can draw, in art pixels: the longest flight of a particle or
    /// the far edge of a picture. It never says less than the truth.
    /// </summary>
    /// <param name="effect">The effect.</param>
    /// <param name="assets">Gives the size of each picture; without it pictures are left out.</param>
    public static int Reach(VisualEffectDefinition effect, AssetCatalog? assets = null)
    {
        ArgumentNullException.ThrowIfNull(effect);
        var reach = 0.0;
        foreach (var group in effect.Particles)
        {
            var seconds = group.LifeMs / 1000.0;
            var flight = (Math.Abs(group.Speed) * seconds) + (0.5 * Math.Abs(group.Gravity) * seconds * seconds);
            var offset = double.Hypot(group.OffsetX, group.OffsetY);
            reach = Math.Max(reach, offset + group.AreaRadius + flight + Math.Max(group.SizeStart, group.SizeEnd));
        }

        foreach (var picture in effect.Pictures)
        {
            if (assets is null || !assets.TryGet(picture.Picture, out var asset))
            {
                continue;
            }

            var side = Math.Max(asset.Width / Math.Max(1, picture.Columns), asset.Height / Math.Max(1, picture.Rows));
            var offset = double.Hypot(picture.OffsetX, picture.OffsetY);
            reach = Math.Max(reach, offset + (side * picture.ScalePercent * Math.Sqrt(2) / 200.0));
        }

        return (int)Math.Ceiling(reach);
    }

    private static void AddPicture(
        DrawListBuilder into,
        VisualEffectPicture picture,
        double ageMs,
        in VisualAnchors anchors,
        VisualAnchors? from,
        int angle,
        int pixel,
        AssetCatalog? assets,
        bool dimGlows,
        VisualRepeat? repeat
    )
    {
        var age = ageMs - picture.StartMs;
        // A lasting effect keeps its pictures going round and drops them the moment it stops.
        var over = repeat is { } lasting ? ageMs >= lasting.StopMs : age >= picture.ShownMs;
        if (age < 0 || over || assets is null || !assets.TryGet(picture.Picture, out var asset))
        {
            return;
        }

        var columns = Math.Max(1, picture.Columns);
        var rows = Math.Max(1, picture.Rows);
        var width = asset.Width / columns;
        var height = asset.Height / rows;
        if (width < 1 || height < 1)
        {
            return;
        }

        var frame = (int)(age / Math.Max(1, picture.FrameMs)) % (columns * rows);
        var source = new RectF(frame % columns * width, frame / columns * height, width, height);
        var wide = Math.Max(1, width * picture.ScalePercent / 100) * pixel;
        var high = Math.Max(1, height * picture.ScalePercent / 100) * pixel;
        var anchor = anchors.At(picture.Anchor);
        var (layer, sort) = Place(picture.Depth, picture.GlowsInDark, anchors.Feet, GlowingPictureSort);
        var turned = picture.Turns ? angle : 0;
        var (offsetX, offsetY) = Turn(picture.OffsetX, picture.OffsetY, turned);
        RectF destination;
        if (picture.Anchor == VisualEffectAnchor.Beam)
        {
            // One frame stretched from the middle of one character to the middle of the other.
            if (from is not { } start || start.Center == anchor)
            {
                return;
            }

            float alongX = anchor.X - start.Center.X;
            float alongY = anchor.Y - start.Center.Y;
            var length = MathF.Sqrt((alongX * alongX) + (alongY * alongY));
            turned = (int)MathF.Round(MathF.Atan2(alongY, alongX) * 180 / MathF.PI);
            destination = new RectF(
                ((start.Center.X + anchor.X - length) / 2) + (picture.OffsetX * pixel),
                ((start.Center.Y + anchor.Y - high) / 2f) + (picture.OffsetY * pixel),
                length,
                high
            );
        }
        else
        {
            destination = new RectF(
                Snap(anchor.X + (offsetX * pixel) - (wide / 2), pixel),
                Snap(anchor.Y + (offsetY * pixel) - (high / 2), pixel),
                wide,
                high
            );
        }

        var tint = new Rgba(
            picture.Tint.R,
            picture.Tint.G,
            picture.Tint.B,
            (byte)(picture.Additive && dimGlows ? picture.Tint.A / 2 : picture.Tint.A)
        );
        into.Add(
            new DrawSprite(picture.Picture, destination, source, layer, sort, tint, SpriteFlip.None)
            {
                Rotation = turned,
                Additive = picture.Additive,
            }
        );
    }

    // Quarter turns only, so whole art pixels stay whole.
    private static (int X, int Y) Turn(int x, int y, int degrees) =>
        degrees switch
        {
            90 => (-y, x),
            180 => (-x, -y),
            270 => (y, -x),
            _ => (x, y),
        };

    // Above the dark no character can be in front, so all glowing pictures are drawn together and then all
    // glowing particles: each change between the two would cost a draw call.
    private const int GlowingPictureSort = 0;

    private const int GlowingParticleSort = 1;

    // One sort value per depth keeps equal pictures of one effect together, around its character.
    private static (int Layer, int Sort) Place(VisualEffectDepth depth, bool glows, WorldPosition feet, int glowingSort)
    {
        if (glows)
        {
            return (SceneLayers.GlowingEffects, glowingSort);
        }

        var sort = depth == VisualEffectDepth.Behind ? feet.Y - 1 : feet.Y + 1;
        return (depth == VisualEffectDepth.Ground ? SceneLayers.GroundEffects : SceneLayers.Characters, sort);
    }

    private static int AddGroup(
        DrawListBuilder into,
        VisualEffectParticles group,
        uint seed,
        double ageMs,
        in VisualAnchors anchors,
        VisualAnchors? from,
        int angle,
        int pixel,
        int limit,
        int thinning,
        bool dimGlows,
        VisualRepeat? repeat
    )
    {
        var drawn = 0;
        var beam = group.Anchor == VisualEffectAnchor.Beam;
        if (beam && (from is not { } start || start.Center == anchors.Center))
        {
            return 0;
        }

        var turned = group.Turns ? angle : 0;
        var (offsetX, offsetY) = Turn(group.OffsetX, group.OffsetY, turned);
        var count = Math.Clamp(group.Count, 0, VisualEffectDefinition.MaxAliveParticles);
        var life = Math.Max(1, group.LifeMs);
        var anchor = anchors.At(group.Anchor);
        var (layer, sort) = Place(group.Depth, group.GlowsInDark, anchors.Feet, GlowingParticleSort);
        // Lasting effects start their pieces again and again, never more often than they can all be kept.
        var cycle = Math.Max(
            Math.Max(100, group.EmitMs > 0 ? group.EmitMs : life),
            (double)count * life / VisualEffectDefinition.MaxAliveParticles
        );
        for (var index = 0; index < count && drawn < limit; index += thinning)
        {
            var birth = group.StartMs + (group.EmitMs <= 0 ? 0 : (double)index * group.EmitMs / count);
            var first = 0L;
            var last = 0L;
            if (repeat is { } lasting)
            {
                var latest = Math.Min(ageMs, lasting.StopMs) - birth;
                if (latest < 0)
                {
                    continue;
                }

                first = Math.Max(0, (long)Math.Floor((ageMs - birth - life) / cycle) + 1);
                last = (long)Math.Floor(latest / cycle);
            }

            for (var wave = first; wave <= last && drawn < limit; wave++)
            {
                var age = ageMs - birth - (wave * cycle);
                if (age < 0 || age >= life)
                {
                    continue;
                }

                var random = Scramble(seed + (uint)(index + (wave * count)));
                var heading =
                    (group.Direction + turned + ((Unit(ref random) - 0.5) * Math.Clamp(group.Spread, 0, 360)))
                    * Math.PI
                    / 180;
                var speed = group.Speed * (0.5 + (Unit(ref random) * 0.5));
                var radius = Math.Sqrt(Unit(ref random)) * group.AreaRadius;
                var around = Unit(ref random) * Math.Tau;
                var seconds = age / 1000;
                var x = offsetX + (Math.Cos(around) * radius) + (Math.Cos(heading) * speed * seconds);
                var y =
                    offsetY
                    + (Math.Sin(around) * radius)
                    + (Math.Sin(heading) * speed * seconds)
                    + (0.5 * group.Gravity * seconds * seconds);

                // A piece that stays behind a flying shot started where the shot was when it appeared.
                double driftX = 0,
                    driftY = 0;
                if (repeat is { } moving && !group.Follows)
                {
                    var flown = age - Math.Max(0, ageMs - moving.StopMs);
                    driftX = -moving.DriftX * flown;
                    driftY = -moving.DriftY * flown;
                }

                var t = age / life;
                var size = Math.Max(1, (int)Math.Round(group.SizeStart + ((group.SizeEnd - group.SizeStart) * t)));
                var color = Blend(group.ColorStart, group.ColorEnd, t);
                if (group.Additive && dimGlows)
                {
                    color = new Rgba(color.R, color.G, color.B, (byte)(color.A / 2));
                }

                if (color.A == 0)
                {
                    continue;
                }

                drawn++;
                // A piece of a beam starts somewhere along it.
                var at = anchor;
                if (beam && from is { } source)
                {
                    var along = Unit(ref random);
                    at = new WorldPosition(
                        source.Center.X + (int)((anchor.X - source.Center.X) * along),
                        source.Center.Y + (int)((anchor.Y - source.Center.Y) * along)
                    );
                }

                var side = size * pixel;
                var rect = new RectF(
                    Snap(at.X + (long)((x * pixel) + driftX - (side / 2.0)), pixel),
                    Snap(at.Y + (long)((y * pixel) + driftY - (side / 2.0)), pixel),
                    side,
                    side
                );
                if (group.Picture is { } picture)
                {
                    into.Add(
                        new DrawSprite(picture, rect, null, layer, sort, color, SpriteFlip.None)
                        {
                            Additive = group.Additive,
                        }
                    );
                }
                else
                {
                    into.Add(new DrawQuad(rect, color, layer, sort) { Additive = group.Additive });
                }
            }
        }

        return drawn;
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
