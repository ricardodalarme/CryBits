using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Client.World;

/// <summary>
/// Turns one replicated ground area into draw commands: a filled shape, a <c>+</c> or <c>!</c> marker
/// that does not rely on colour, and a runway bar that shows the warning or time to the next pulse.
/// </summary>
/// <remarks>
/// The overlay uses only rectangle commands, so the MonoGame and Skia renderers draw the same pixels
/// without a new primitive. Friendly areas use a plus marker and enemy areas use an exclamation mark;
/// the outline and marker keep the meaning readable when red and green are hard to tell apart. Ground
/// areas draw over the tiles, and raised-floor areas draw over the fringe and below their characters.
/// </remarks>
public static class GroundAreaOverlay
{
    private const int CircleStrips = 18;
    private const int ConeStrips = 32;
    private const float OutlineWidth = 36f;
    private const float MarkerSize = 0.36f * WorldUnits.PerTile;
    private const float MarkerThickness = 0.11f * WorldUnits.PerTile;
    private const float MarkerGap = 0.12f * WorldUnits.PerTile;
    private const float BarHeight = 0.09f * WorldUnits.PerTile;
    private const float BarGap = 0.14f * WorldUnits.PerTile;
    private const float BarPadding = 18f;

    private static readonly Rgba FriendlyFill = new(70, 180, 235, 58);
    private static readonly Rgba FriendlyLine = new(115, 225, 255, 230);
    private static readonly Rgba FriendlyMark = new(205, 248, 255, 245);
    private static readonly Rgba EnemyFill = new(236, 76, 48, 62);
    private static readonly Rgba EnemyLine = new(255, 132, 92, 235);
    private static readonly Rgba EnemyMark = new(255, 232, 210, 250);
    private static readonly Rgba BarBack = new(12, 14, 20, 220);
    private static readonly Rgba BarTick = new(8, 10, 14, 220);

    /// <summary>Whether an area is in the local player's friendly list.</summary>
    /// <param name="friends">The owner-scoped friendly area keys replicated to the local player.</param>
    /// <param name="area">The area entity's durable key.</param>
    /// <returns>
    /// <see langword="true"/> for the local player's own or party areas; environment areas and
    /// other players' areas are not in the list, so they draw as hostile.
    /// </returns>
    public static bool IsFriendly(in AreaFriends friends, EntityKey area) => friends.Contains(area);

    /// <summary>Adds the commands of one ground area to a list.</summary>
    /// <param name="list">The draw list to append to.</param>
    /// <param name="anchor">The area's anchor position, facing and floor.</param>
    /// <param name="area">The replicated public view of the area.</param>
    /// <param name="friendly">Whether the area belongs to the local player or their party.</param>
    /// <param name="nowTick">The current authoritative server tick.</param>
    /// <exception cref="ArgumentNullException"><paramref name="list"/> is <see langword="null"/>.</exception>
    public static void Draw(DrawListBuilder list, in Position anchor, in AreaView area, bool friendly, long nowTick)
    {
        ArgumentNullException.ThrowIfNull(list);

        if (!anchor.Facing.IsCardinal() && area.Shape is AreaShape.Line or AreaShape.Cone)
        {
            return;
        }

        int layer = anchor.Floor == Floors.Ground
            ? SceneLayers.GroundWarnings
            : SceneLayers.RaisedWarnings;
        Rgba fill = friendly ? FriendlyFill : EnemyFill;
        Rgba line = friendly ? FriendlyLine : EnemyLine;
        Rgba mark = friendly ? FriendlyMark : EnemyMark;

        AddShape(list, anchor, area, line, OutlineWidth, layer);
        AddShape(list, anchor, area, fill, 0f, layer);
        AddMarkers(list, anchor, area, friendly, mark, layer);
        AddRunway(list, anchor, area, friendly, nowTick, line, mark, layer);
    }

    private static void AddShape(
        DrawListBuilder list,
        in Position anchor,
        in AreaView area,
        Rgba color,
        float expand,
        int layer)
    {
        const float unit = WorldUnits.PerTile;
        float x = anchor.World.X;
        float y = anchor.World.Y;

        switch (area.Shape)
        {
            case AreaShape.Circle:
                AddCircle(list, x, y, (area.RadiusTiles * unit) + expand, color, layer);
                break;

            case AreaShape.Rectangle:
                float halfWidth = ((area.WidthTiles * unit) / 2f) + expand;
                float halfHeight = ((area.HeightTiles * unit) / 2f) + expand;
                list.Add(new DrawQuad(
                    new RectF(x - halfWidth, y - halfHeight, halfWidth * 2f, halfHeight * 2f),
                    color,
                    layer,
                    0));
                break;

            case AreaShape.Line:
                RectF line = LineRect(anchor, area, expand);
                list.Add(new DrawQuad(line, color, layer, 0));
                break;

            case AreaShape.Cone:
                AddCone(list, anchor, area, color, expand, layer);
                break;
        }
    }

    private static void AddCircle(
        DrawListBuilder list,
        float cx,
        float cy,
        float radius,
        Rgba color,
        int layer)
    {
        if (radius <= 0f)
        {
            return;
        }

        float diameter = radius * 2f;
        float top = cy - radius;
        for (var index = 0; index < CircleStrips; index++)
        {
            float t0 = (float)index / CircleStrips;
            float t1 = (float)(index + 1) / CircleStrips;
            float y0 = top + (t0 * diameter);
            float y1 = top + (t1 * diameter);
            float middle = ((t0 + t1) / 2f * 2f) - 1f;
            float dy = middle * radius;
            float half = MathF.Sqrt(MathF.Max(0f, (radius * radius) - (dy * dy)));
            if (half <= 0f)
            {
                continue;
            }

            list.Add(new DrawQuad(
                new RectF(cx - half, y0, half * 2f, (y1 - y0) + 1f),
                color,
                layer,
                0));
        }
    }

    private static RectF LineRect(in Position anchor, in AreaView area, float expand)
    {
        const float unit = WorldUnits.PerTile;
        float x = anchor.World.X;
        float y = anchor.World.Y;
        float length = (area.LengthTiles * unit) + (expand * 2f);
        float half = ((area.WidthTiles * unit) / 2f) + expand;

        return anchor.Facing switch
        {
            Direction.Right => new RectF(x - expand, y - half, length, half * 2f),
            Direction.Left => new RectF(x - (area.LengthTiles * unit) - expand, y - half, length, half * 2f),
            Direction.Down => new RectF(x - half, y - expand, half * 2f, length),
            Direction.Up => new RectF(x - half, y - (area.LengthTiles * unit) - expand, half * 2f, length),
            _ => RectF.Empty,
        };
    }

    private static void AddCone(
        DrawListBuilder list,
        in Position anchor,
        in AreaView area,
        Rgba color,
        float expand,
        int layer)
    {
        const float unit = WorldUnits.PerTile;
        const float Slope = 1.7320508f;
        float x = anchor.World.X;
        float y = anchor.World.Y;
        float radius = (area.LengthTiles * unit) + expand;

        for (var index = 0; index < ConeStrips; index++)
        {
            float start = radius * index / ConeStrips;
            float end = radius * (index + 1) / ConeStrips;
            float middle = (start + end) * 0.5f;
            float half = Math.Min(
                Slope * middle,
                MathF.Sqrt(MathF.Max(0f, (radius * radius) - (middle * middle))));
            if (half <= 0f)
            {
                continue;
            }

            half += expand;
            RectF rect = anchor.Facing switch
            {
                Direction.Right => new RectF(x + start, y - half, (end - start) + 1f, half * 2f),
                Direction.Left => new RectF(x - end, y - half, (end - start) + 1f, half * 2f),
                Direction.Down => new RectF(x - half, y + start, half * 2f, (end - start) + 1f),
                Direction.Up => new RectF(x - half, y - end, half * 2f, (end - start) + 1f),
                _ => RectF.Empty,
            };
            list.Add(new DrawQuad(rect, color, layer, 0));
        }
    }

    private static void AddMarkers(
        DrawListBuilder list,
        in Position anchor,
        in AreaView area,
        bool friendly,
        Rgba color,
        int layer)
    {
        ShapeBounds(area, anchor, out float minX, out float minY, out float maxX, out float maxY);
        const float unit = WorldUnits.PerTile;
        int span = Math.Max(1, (int)MathF.Ceiling(Math.Max(maxX - minX, maxY - minY) / unit));
        int step = Math.Max(1, span / 4);
        var first = new WorldPosition((int)MathF.Floor(minX), (int)MathF.Floor(minY)).ToTile();
        var last = new WorldPosition((int)MathF.Ceiling(maxX), (int)MathF.Ceiling(maxY)).ToTile();
        var markers = 0;

        for (int tileY = first.Y; tileY <= last.Y; tileY += step)
        {
            for (int tileX = first.X; tileX <= last.X; tileX += step)
            {
                var center = new TilePosition(tileX, tileY).ToWorldCenter();
                if (!AreaGeometry.Contains(
                        area.Shape,
                        anchor,
                        area.RadiusTiles,
                        area.LengthTiles,
                        area.WidthTiles,
                        area.HeightTiles,
                        center))
                {
                    continue;
                }

                AddMarker(list, center.X, center.Y, friendly, color, layer);
                markers++;
                if (markers >= 64)
                {
                    return;
                }
            }
        }
    }

    private static void AddMarker(
        DrawListBuilder list,
        float x,
        float y,
        bool friendly,
        Rgba color,
        int layer)
    {
        if (friendly)
        {
            // A plus sign cannot be confused with the enemy mark without colour.
            list.Add(new DrawQuad(
                new RectF(x - (MarkerSize / 2f), y - (MarkerThickness / 2f), MarkerSize, MarkerThickness),
                color,
                layer,
                0));
            list.Add(new DrawQuad(
                new RectF(x - (MarkerThickness / 2f), y - (MarkerSize / 2f), MarkerThickness, MarkerSize),
                color,
                layer,
                0));
            return;
        }

        // Enemy areas carry an exclamation mark: a tall bar and a separate dot.
        float top = y - (MarkerSize / 2f);
        float bottom = y + (MarkerSize / 2f);
        float barHeight = MarkerSize - MarkerThickness - MarkerGap;
        list.Add(new DrawQuad(
            new RectF(x - (MarkerThickness / 2f), top, MarkerThickness, barHeight),
            color,
            layer,
            0));
        list.Add(new DrawQuad(
            new RectF(x - (MarkerThickness / 2f), bottom - MarkerThickness, MarkerThickness, MarkerThickness),
            color,
            layer,
            0));
    }

    private static void AddRunway(
        DrawListBuilder list,
        in Position anchor,
        in AreaView area,
        bool friendly,
        long nowTick,
        Rgba line,
        Rgba mark,
        int layer)
    {
        float fraction;
        if (nowTick < area.WarningUntilTick)
        {
            long duration = Math.Max(1, area.WarningUntilTick - area.StartTick);
            long remaining = Math.Clamp(area.WarningUntilTick - nowTick, 0, duration);
            fraction = (float)remaining / duration;
        }
        else
        {
            long interval = Math.Max(1, area.PulseIntervalTicks);
            long remaining = Math.Clamp(area.NextPulseTick - nowTick, 0, interval);
            fraction = (float)remaining / interval;
        }

        fraction = Math.Clamp(fraction, 0f, 1f);
        ShapeBounds(area, anchor, out float minX, out float minY, out float maxX, out _);
        const float unit = WorldUnits.PerTile;
        float width = Math.Clamp(maxX - minX, 2f * unit, 4f * unit);
        float centerX = (minX + maxX) / 2f;
        float left = centerX - (width / 2f);
        float top = minY - BarGap - BarHeight;
        var back = new RectF(left - BarPadding, top - BarPadding, width + (BarPadding * 2f), BarHeight + (BarPadding * 2f));
        list.Add(new DrawQuad(back, BarBack, layer, 0));
        list.Add(new DrawQuad(
            new RectF(left, top, width * fraction, BarHeight),
            friendly ? line : mark,
            layer,
            0));

        // Quarter ticks keep the scale readable without colour.
        for (var index = 1; index < 4; index++)
        {
            float tickX = left + (width * index / 4f);
            list.Add(new DrawQuad(
                new RectF(tickX - 6f, top, 12f, BarHeight),
                BarTick,
                layer,
                0));
        }
    }

    private static void ShapeBounds(
        in AreaView area,
        in Position anchor,
        out float minX,
        out float minY,
        out float maxX,
        out float maxY)
    {
        const float unit = WorldUnits.PerTile;
        float x = anchor.World.X;
        float y = anchor.World.Y;

        switch (area.Shape)
        {
            case AreaShape.Circle:
                float radius = area.RadiusTiles * unit;
                minX = x - radius;
                maxX = x + radius;
                minY = y - radius;
                maxY = y + radius;
                break;

            case AreaShape.Rectangle:
                float halfWidth = (area.WidthTiles * unit) / 2f;
                float halfHeight = (area.HeightTiles * unit) / 2f;
                minX = x - halfWidth;
                maxX = x + halfWidth;
                minY = y - halfHeight;
                maxY = y + halfHeight;
                break;

            case AreaShape.Line:
                RectF line = LineRect(anchor, area, 0f);
                minX = line.X;
                minY = line.Y;
                maxX = line.Right;
                maxY = line.Bottom;
                break;

            default:
                float reach = area.LengthTiles * unit;
                minX = x - reach;
                maxX = x + reach;
                minY = y - reach;
                maxY = y + reach;
                break;
        }
    }
}
