using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using static CryBits.Rendering.ArtMath;

namespace CryBits.Rendering.Atmosphere;

/// <summary>
/// Draws the falling particles, drifting fog and lightning of a weather. Where everything is follows
/// from the time alone, so nothing is kept between frames and every backend draws the same sky.
/// </summary>
public static class WeatherField
{
    private const int MaxFlashesPerMinute = 30;

    private const double FlashGapSeconds = 1.2;

    // The size of the view the particle count of a weather is written for, in art pixels.
    private const long ReferenceArea = 427L * 240L;

    /// <summary>Appends the particles of a weather.</summary>
    /// <param name="into">The list being built.</param>
    /// <param name="view">The visible world.</param>
    /// <param name="pixel">The side of one art pixel in world units.</param>
    /// <param name="weather">The weather.</param>
    /// <param name="seconds">The time of the sky.</param>
    /// <param name="amount">How much of the weather is there, from 0 to 1.</param>
    public static void AddParticles(
        DrawListBuilder into,
        WorldBounds view,
        int pixel,
        WeatherDefinition weather,
        double seconds,
        float amount
    )
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(weather);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixel, 1);

        var area = (long)view.Width / pixel * (view.Height / pixel);
        var count = (int)
            Math.Min(
                WeatherDefinition.MaxParticles,
                Math.Clamp(weather.Particles, 0, WeatherDefinition.MaxParticles) * area / ReferenceArea
            );
        count = (int)(count * Math.Clamp(amount, 0f, 1f));
        if (count == 0 || view.IsEmpty)
        {
            return;
        }

        var color = new Rgba(weather.Color.R, weather.Color.G, weather.Color.B, weather.Color.A);
        var width = Math.Clamp(weather.Width, 1, 16) * pixel;
        var length = Math.Clamp(weather.Length, 1, 32) * pixel;

        // A wider and taller box than the view, so particles enter from outside instead of appearing.
        var spanX = view.Width + (64 * pixel);
        var spanY = view.Height + (64 * pixel);
        var left = view.X - (32 * pixel);
        var top = view.Y - (32 * pixel);
        for (var index = 0; index < count; index++)
        {
            var seed = Scramble((uint)index);
            // Each particle is a little faster or slower, so they do not fall as one sheet.
            var speed = 0.8 + ((seed >> 24) / 640.0);
            var x =
                Wrap(seed % 65521 * spanX / 65521 + (long)(seconds * weather.Wind * speed * pixel) - left, spanX)
                + left;
            var y =
                Wrap(
                    Scramble(seed) % 65521 * spanY / 65521 + (long)(seconds * weather.FallSpeed * speed * pixel) - top,
                    spanY
                ) + top;
            if (weather.Sway > 0)
            {
                x += (long)(Math.Sin((seconds * 1.7) + (seed % 628 / 100.0)) * weather.Sway) * pixel;
            }

            var px = Snap(x, pixel);
            var py = Snap(y, pixel);
            if (weather.Picture is { } picture)
            {
                into.Add(
                    new DrawSprite(
                        picture,
                        new RectF(px, py, width, length),
                        null,
                        SceneLayers.Weather,
                        0,
                        color,
                        SpriteFlip.None
                    )
                );
            }
            else if (length > width && weather.Wind != 0 && weather.FallSpeed != 0)
            {
                // A slanted streak is three short pieces, each shifted along the wind.
                var piece = Snap(length / 3, pixel) + pixel;
                var slant = Snap((long)piece * weather.Wind / weather.FallSpeed, pixel);
                for (var part = 0; part < 3; part++)
                {
                    into.Add(
                        new DrawQuad(
                            new RectF(px + (part * slant), py + (part * piece), width, piece),
                            color,
                            SceneLayers.Weather,
                            0
                        )
                    );
                }
            }
            else
            {
                into.Add(new DrawQuad(new RectF(px, py, width, length), color, SceneLayers.Weather, 0));
            }
        }

        if (weather.Splashes)
        {
            AddSplashes(into, view, pixel, color, count / 4, seconds);
        }
    }

    /// <summary>Appends a fog picture drifting over the view, tiled.</summary>
    /// <param name="into">The list being built.</param>
    /// <param name="view">The visible world.</param>
    /// <param name="pixel">The side of one art pixel in world units.</param>
    /// <param name="picture">The fog picture.</param>
    /// <param name="width">The width of the picture in art pixels.</param>
    /// <param name="height">The height of the picture in art pixels.</param>
    /// <param name="opacity">How much it hides, from 0 to 1.</param>
    /// <param name="seconds">The time of the sky.</param>
    public static void AddFog(
        DrawListBuilder into,
        WorldBounds view,
        int pixel,
        AssetId picture,
        int width,
        int height,
        float opacity,
        double seconds
    )
    {
        ArgumentNullException.ThrowIfNull(into);

        var alpha = (byte)Math.Clamp((int)(opacity * 255f), 0, 255);
        if (alpha == 0 || width <= 0 || height <= 0 || view.IsEmpty)
        {
            return;
        }

        var tileWidth = width * pixel;
        var tileHeight = height * pixel;
        // Wrapped first: the sky's time counts from long ago.
        var driftX = Snap(Wrap((long)(seconds * 6 * pixel), tileWidth), pixel);
        var driftY = Snap(Wrap((long)(seconds * 2 * pixel), tileHeight), pixel);
        var startX = view.X - (int)Wrap(view.X - driftX, tileWidth);
        var startY = view.Y - (int)Wrap(view.Y - driftY, tileHeight);
        for (var y = startY; y < view.Bottom; y += tileHeight)
        {
            for (var x = startX; x < view.Right; x += tileWidth)
            {
                into.Add(
                    new DrawSprite(
                        picture,
                        new RectF(x, y, tileWidth, tileHeight),
                        null,
                        SceneLayers.Weather,
                        1,
                        new Rgba(255, 255, 255, alpha),
                        SpriteFlip.None
                    )
                );
            }
        }
    }

    /// <summary>
    /// How bright the lightning is at a moment, from 0 to 1. Flashes follow from the time alone, so every
    /// player of a map sees them together.
    /// </summary>
    /// <param name="perMinute">Flashes per minute.</param>
    /// <param name="seconds">The time of the sky.</param>
    /// <param name="flash">The number of the newest flash, so a sound can follow each one once.</param>
    /// <returns>The brightness.</returns>
    public static float Lightning(int perMinute, double seconds, out long flash)
    {
        flash = -1;
        if (perMinute <= 0 || seconds < 0)
        {
            return 0f;
        }

        // At most one flash per slot, at a different moment of each, and never close to the next one:
        // flashing several times a second can harm people.
        var slot = 60.0 / Math.Min(perMinute, MaxFlashesPerMinute);
        var index = (long)(seconds / slot);
        var at = (index * slot) + (Scramble((uint)index) % 1000 / 1000.0 * (slot - FlashGapSeconds));
        var age = seconds - at;
        if (age < 0)
        {
            return 0f;
        }

        flash = index;
        return age switch
        {
            < 0.08 => 1f,
            < 0.14 => 0.2f,
            < 0.22 => 0.8f,
            < 0.6 => (float)(0.8 * (0.6 - age) / 0.38),
            _ => 0f,
        };
    }

    private static void AddSplashes(
        DrawListBuilder into,
        WorldBounds view,
        int pixel,
        Rgba color,
        int count,
        double seconds
    )
    {
        for (var index = 0; index < count; index++)
        {
            // Every splash lives a quarter of a second and then lands somewhere else.
            var time = (seconds * 4) + (Scramble((uint)index + 7919u) % 1000 / 1000.0);
            var life = time - Math.Floor(time);
            var seed = Scramble((uint)index * 31u + (uint)(long)time);
            var x = Snap(view.X + (seed % 65521 * view.Width / 65521), pixel);
            var y = Snap(view.Y + (Scramble(seed) % 65521 * view.Height / 65521), pixel);
            var spread = (1 + (int)(life * 3)) * pixel;
            var faded = color.WithAlpha((byte)(color.A * (1 - life)));
            into.Add(new DrawQuad(new RectF(x - spread, y, pixel, pixel), faded, SceneLayers.Weather, 0));
            into.Add(new DrawQuad(new RectF(x + spread, y, pixel, pixel), faded, SceneLayers.Weather, 0));
        }
    }
}
