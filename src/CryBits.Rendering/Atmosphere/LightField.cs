using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Rendering.Atmosphere;

/// <summary>
/// Turns darkness and lights into flat rectangles, in steps that fit pixel art. Every backend that
/// draws a quad draws the same night.
/// </summary>
/// <remarks>
/// The view is cut into world-aligned cells. A cell is as dark as the map unless a light reaches it, and
/// neighbouring cells of one colour are joined into one rectangle. The working buffers are kept between
/// frames, so one instance serves one view.
/// </remarks>
public sealed class LightField
{
    private const int Steps = 6;

    // How strongly a light tints what it shows, at full darkness.
    private const float Glow = 0.20f;

    private float[] _light = [];
    private float[] _red = [];
    private float[] _green = [];
    private float[] _blue = [];

    // The blending lights: the brightest one in each cell, and their colours weighted by strength.
    private float[] _blendMost = [];
    private float[] _blendSum = [];
    private float[] _blendRed = [];
    private float[] _blendGreen = [];
    private float[] _blendBlue = [];

    /// <summary>The colour of an unlit map with no sky above it.</summary>
    /// <param name="percent">How dark, from 0 to 100.</param>
    /// <returns>The colour to pass to <see cref="Add"/>.</returns>
    public static Rgba Darkness(int percent) => new(5, 7, 18, (byte)(Math.Clamp(percent, 0, 100) * 255 / 100));

    /// <summary>Appends the darkness of one view.</summary>
    /// <param name="into">The list being built.</param>
    /// <param name="view">The visible world.</param>
    /// <param name="cell">The side of one cell in world units.</param>
    /// <param name="darkness">The colour of the unlit world; its alpha is how much it hides.</param>
    /// <param name="lights">Every light that may reach the view.</param>
    /// <param name="tick">The animation tick that moves flickering lights.</param>
    public void Add(
        DrawListBuilder into,
        WorldBounds view,
        int cell,
        Rgba darkness,
        IReadOnlyList<LightSource> lights,
        ulong tick
    )
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(lights);
        ArgumentOutOfRangeException.ThrowIfLessThan(cell, 1);

        if (darkness.A == 0)
        {
            return;
        }

        var firstX = FloorDivide(view.X, cell);
        var firstY = FloorDivide(view.Y, cell);
        var columns = FloorDivide(view.Right - 1, cell) - firstX + 1;
        var rows = FloorDivide(view.Bottom - 1, cell) - firstY + 1;
        if (columns <= 0 || rows <= 0)
        {
            return;
        }

        Reset(columns * rows);
        for (var index = 0; index < lights.Count; index++)
        {
            Shine(lights[index], index, tick, cell, firstX, firstY, columns, rows);
        }

        AddBlended(columns * rows);

        for (var row = 0; row < rows; row++)
        {
            var start = 0;
            var color = Shade(row * columns, darkness);
            for (var column = 1; column <= columns; column++)
            {
                var next = column < columns ? Shade((row * columns) + column, darkness) : default;
                if (column < columns && next == color)
                {
                    continue;
                }

                if (color.A != 0)
                {
                    into.Add(
                        new DrawQuad(
                            new RectF((firstX + start) * cell, (firstY + row) * cell, (column - start) * cell, cell),
                            color,
                            SceneLayers.Lighting,
                            0
                        )
                    );
                }

                start = column;
                color = next;
            }
        }
    }

    private void Reset(int cells)
    {
        if (_light.Length < cells)
        {
            _light = new float[cells];
            _red = new float[cells];
            _green = new float[cells];
            _blue = new float[cells];
            _blendMost = new float[cells];
            _blendSum = new float[cells];
            _blendRed = new float[cells];
            _blendGreen = new float[cells];
            _blendBlue = new float[cells];
            return;
        }

        Array.Clear(_light, 0, cells);
        Array.Clear(_red, 0, cells);
        Array.Clear(_green, 0, cells);
        Array.Clear(_blue, 0, cells);
        Array.Clear(_blendMost, 0, cells);
        Array.Clear(_blendSum, 0, cells);
        Array.Clear(_blendRed, 0, cells);
        Array.Clear(_blendGreen, 0, cells);
        Array.Clear(_blendBlue, 0, cells);
    }

    private void AddBlended(int cells)
    {
        for (var at = 0; at < cells; at++)
        {
            if (_blendSum[at] <= 0f)
            {
                continue;
            }

            var share = _blendMost[at] / _blendSum[at];
            _light[at] += _blendMost[at];
            _red[at] += _blendRed[at] * share;
            _green[at] += _blendGreen[at] * share;
            _blue[at] += _blendBlue[at] * share;
        }
    }

    private void Shine(
        LightSource light,
        int index,
        ulong tick,
        int cell,
        int firstX,
        int firstY,
        int columns,
        int rows
    )
    {
        float radius = light.Radius;
        if (light.Flickers)
        {
            // Two slow waves of different length, offset per light so a row of torches does not pulse as one.
            var time = (tick + ((ulong)index * 17UL)) % 100_000UL;
            radius *= 1f + (0.05f * MathF.Sin(time * 0.31f)) + (0.03f * MathF.Sin(time * 0.87f));
        }

        if (radius <= 0f)
        {
            return;
        }

        var reach = (int)MathF.Ceiling(radius);
        var left = Math.Max(0, FloorDivide(light.X - reach, cell) - firstX);
        var right = Math.Min(columns - 1, FloorDivide(light.X + reach, cell) - firstX);
        var top = Math.Max(0, FloorDivide(light.Y - reach, cell) - firstY);
        var bottom = Math.Min(rows - 1, FloorDivide(light.Y + reach, cell) - firstY);
        for (var row = top; row <= bottom; row++)
        {
            var dy = ((firstY + row) * cell) + (cell / 2) - light.Y;
            for (var column = left; column <= right; column++)
            {
                var dx = ((firstX + column) * cell) + (cell / 2) - light.X;
                var distance = MathF.Sqrt(((float)dx * dx) + ((float)dy * dy)) / radius;
                if (distance >= 1f)
                {
                    continue;
                }

                // Full light in the middle, fading over the outer two thirds.
                var strength = (distance <= 0.34f ? 1f : (1f - distance) / 0.66f) * light.Strength;
                var at = (row * columns) + column;
                if (light.Blends)
                {
                    _blendMost[at] = Math.Max(_blendMost[at], strength);
                    _blendSum[at] += strength;
                    _blendRed[at] += light.Color.R * strength;
                    _blendGreen[at] += light.Color.G * strength;
                    _blendBlue[at] += light.Color.B * strength;
                    continue;
                }

                _light[at] += strength;
                _red[at] += light.Color.R * strength;
                _green[at] += light.Color.G * strength;
                _blue[at] += light.Color.B * strength;
            }
        }
    }

    // The dark and the glow of a cell, composed into one translucent colour.
    private Rgba Shade(int at, Rgba darkness)
    {
        var sum = _light[at];
        if (sum <= 0f)
        {
            return darkness;
        }

        var lit = MathF.Ceiling(MathF.Min(1f, sum) * Steps) / Steps;
        var full = darkness.A / 255f;
        var dark = full * (1f - lit);
        var glow = full * lit * Glow;
        var alpha = dark + (glow * (1f - dark));
        if (alpha <= 0f)
        {
            return new Rgba(0, 0, 0, 0);
        }

        // Rounded so that neighbouring cells of nearly one colour join.
        byte Mix(float tint, byte shade)
        {
            var value = ((tint / sum * glow * (1f - dark)) + (shade * dark)) / alpha;
            return (byte)Math.Clamp((int)(MathF.Round(value / 8f) * 8f), 0, 255);
        }

        return new Rgba(
            Mix(_red[at], darkness.R),
            Mix(_green[at], darkness.G),
            Mix(_blue[at], darkness.B),
            (byte)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255)
        );
    }

    private static int FloorDivide(int value, int divisor) => value >= 0 ? value / divisor : ~(~value / divisor);
}
