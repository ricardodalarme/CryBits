using System.Collections.Immutable;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Rendering.Map;

/// <summary>
/// Builds renderer-agnostic map overview surfaces and minimap marker overlays (ADR-062).
/// </summary>
/// <remarks>
/// Both the game client (MonoGame) and editor/headless tests (Skia) execute the resulting
/// <see cref="SceneFrame"/> and <see cref="DrawList"/> without duplicating map or marker geometry.
/// </remarks>
public static class MinimapSceneBuilder
{
    /// <summary>The widest zoom level (farthest out).</summary>
    public const int MinZoom = 1;

    /// <summary>The closest zoom level (farthest in).</summary>
    public const int MaxZoom = 4;

    /// <summary>The default minimap zoom level.</summary>
    public const int DefaultZoom = 2;

    private static readonly Rgba OutlineColor = new(12, 14, 22, 240);
    private static readonly Rgba ExitArchColor = new(245, 194, 66, 255);
    private static readonly Rgba ExitOpeningColor = new(22, 24, 34, 255);
    private static readonly Rgba PlayerFillColor = new(238, 252, 255, 255);
    private static readonly Rgba PlayerAccentColor = new(78, 206, 255, 255);

    /// <summary>Returns how many tiles fit across the minimap viewport at a zoom level.</summary>
    /// <param name="zoom">The zoom level; clamped to <see cref="MinZoom"/>..<see cref="MaxZoom"/>.</param>
    /// <returns>The span across the viewport, in tiles.</returns>
    public static int VisibleSpanTiles(int zoom) =>
        Math.Clamp(zoom, MinZoom, MaxZoom) switch
        {
            1 => 44,
            2 => 28,
            3 => 18,
            _ => 12,
        };

    /// <summary>
    /// Builds a one-time static map overview <see cref="SceneFrame"/> from the map's tiles, or from its
    /// custom minimap picture when the map defines one.
    /// </summary>
    /// <param name="scenes">The shared scene builder that caches chunk draw lists.</param>
    /// <param name="map">The map to draw.</param>
    /// <param name="revision">The active content revision.</param>
    /// <param name="maxDimensionPixels">The target cap for the baked surface's longer side, in pixels.</param>
    /// <returns>The static map frame and its pixel dimensions via <see cref="SceneFrame.Camera"/>.</returns>
    public static SceneFrame BuildMapSurface(
        SceneBuilder scenes,
        MapContent map,
        ContentRevision revision,
        int maxDimensionPixels = 512
    )
    {
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDimensionPixels, 1);

        var bounds = map.Definition.Bounds;
        var widthTiles = Math.Max(1, bounds.Width);
        var heightTiles = Math.Max(1, bounds.Height);
        var longestSide = Math.Max(widthTiles, heightTiles);
        var pixelsPerTile = Math.Clamp(maxDimensionPixels / longestSide, 1, 16);
        var surfaceWidth = Math.Max(1, widthTiles * pixelsPerTile);
        var surfaceHeight = Math.Max(1, heightTiles * pixelsPerTile);

        var camera = new CameraView(
            bounds.X * WorldUnits.PerTile,
            bounds.Y * WorldUnits.PerTile,
            pixelsPerTile,
            WorldUnits.PerTile,
            surfaceWidth,
            surfaceHeight
        );

        if (map.Definition.Minimap.Picture is { } picture)
        {
            var builder = new DrawListBuilder();
            builder.Add(new SetCamera(camera));
            builder.Add(
                new DrawSprite(
                    picture,
                    new RectF(
                        (float)bounds.X * WorldUnits.PerTile,
                        (float)bounds.Y * WorldUnits.PerTile,
                        (float)widthTiles * WorldUnits.PerTile,
                        (float)heightTiles * WorldUnits.PerTile
                    ),
                    null,
                    SceneLayers.Ground,
                    0,
                    Rgba.White,
                    SpriteFlip.None
                )
            );
            return new SceneFrame(builder.Build(), camera, revision, 0);
        }

        return scenes.Build(
            new SceneBuildRequest
            {
                Map = map,
                Revision = revision,
                Camera = camera,
                Replica = null,
                CullChunks = false,
            }
        );
    }

    /// <summary>
    /// Collects exit markers from a map's warp edges and warp areas, merging adjacent warp tiles that
    /// lead to the same destination map into one doorway marker at their center.
    /// </summary>
    /// <param name="map">The map definition.</param>
    /// <returns>The clustered exit markers.</returns>
    public static ImmutableArray<MinimapExit> CollectExits(MapDefinition map)
    {
        ArgumentNullException.ThrowIfNull(map);

        var warps = map.Warps;
        var areas = map.Areas;
        if (warps.IsEmpty && areas.IsEmpty)
        {
            return [];
        }

        var results = ImmutableArray.CreateBuilder<MinimapExit>();
        if (!warps.IsEmpty)
        {
            var visited = new bool[warps.Length];
            var queue = new int[warps.Length];
            for (var start = 0; start < warps.Length; start++)
            {
                if (visited[start])
                {
                    continue;
                }

                visited[start] = true;
                var target = warps[start].Target.Map;
                var head = 0;
                var tail = 0;
                queue[tail++] = start;
                long sumX = 0;
                long sumY = 0;
                var count = 0;

                while (head < tail)
                {
                    var current = queue[head++];
                    var tile = warps[current].From;
                    sumX += ((long)tile.X * WorldUnits.PerTile) + (WorldUnits.PerTile / 2);
                    sumY += ((long)tile.Y * WorldUnits.PerTile) + (WorldUnits.PerTile / 2);
                    count++;

                    for (var other = start + 1; other < warps.Length; other++)
                    {
                        if (visited[other] || warps[other].Target.Map != target)
                        {
                            continue;
                        }

                        var candidate = warps[other].From;
                        if (Math.Abs((long)candidate.X - tile.X) <= 1 && Math.Abs((long)candidate.Y - tile.Y) <= 1)
                        {
                            visited[other] = true;
                            queue[tail++] = other;
                        }
                    }
                }

                results.Add(new MinimapExit(new WorldPosition((int)(sumX / count), (int)(sumY / count)), target));
            }
        }

        foreach (var area in areas)
        {
            if (area.Kind == MapAreaKind.Warp && area.Warp is { } warp)
            {
                results.Add(
                    new MinimapExit(
                        new WorldPosition(area.Rect.X + (area.Rect.Width / 2), area.Rect.Y + (area.Rect.Height / 2)),
                        warp.Map
                    )
                );
            }
        }

        return results.ToImmutable();
    }

    /// <summary>
    /// Where the corner minimap looks: at the player, held inside the map so nothing beyond its edges shows. A
    /// map smaller than the view is centred on that axis.
    /// </summary>
    /// <param name="mapBounds">The map's tile bounds.</param>
    /// <param name="player">The local player's world position.</param>
    /// <param name="zoom">The zoom level.</param>
    /// <param name="round">
    /// Whether the minimap is circular. A corner of the map lies outside the circle, so there the view gives way
    /// just enough to keep the player inside it.
    /// </param>
    public static WorldPosition Focus(TileRect mapBounds, WorldPosition player, int zoom, bool round)
    {
        var span = VisibleSpanTiles(zoom) * WorldUnits.PerTile;
        var x = FocusAxis(player.X, mapBounds.X * WorldUnits.PerTile, mapBounds.Width * WorldUnits.PerTile, span);
        var y = FocusAxis(player.Y, mapBounds.Y * WorldUnits.PerTile, mapBounds.Height * WorldUnits.PerTile, span);
        if (round)
        {
            float dx = player.X - x;
            float dy = player.Y - y;
            var distance = MathF.Sqrt((dx * dx) + (dy * dy));
            var rim = span * 0.45f;
            if (distance > rim)
            {
                var pull = 1f - (rim / distance);
                x += (int)MathF.Round(dx * pull);
                y += (int)MathF.Round(dy * pull);
            }
        }

        return new WorldPosition(x, y);
    }

    private static int FocusAxis(int player, int start, int length, int span) =>
        length <= span ? start + (length / 2) : Math.Clamp(player, start + (span / 2), start + length - (span / 2));

    /// <summary>
    /// Computes the destination rectangle of a map's baked surface inside the minimap viewport.
    /// </summary>
    /// <param name="mapBounds">The map's tile bounds.</param>
    /// <param name="focus">The world position centered in the minimap.</param>
    /// <param name="viewPixels">The square minimap side length, in pixels.</param>
    /// <param name="zoom">The zoom level.</param>
    /// <returns>The destination rectangle in minimap pixel coordinates.</returns>
    public static RectF MapDestinationInView(TileRect mapBounds, WorldPosition focus, int viewPixels, int zoom)
    {
        var spanUnits = VisibleSpanTiles(zoom) * WorldUnits.PerTile;
        var scale = (float)viewPixels / spanUnits;
        var viewOriginX = focus.X - (spanUnits * 0.5f);
        var viewOriginY = focus.Y - (spanUnits * 0.5f);
        var mapWorldX = (float)mapBounds.X * WorldUnits.PerTile;
        var mapWorldY = (float)mapBounds.Y * WorldUnits.PerTile;
        var mapWorldW = (float)Math.Max(1, mapBounds.Width) * WorldUnits.PerTile;
        var mapWorldH = (float)Math.Max(1, mapBounds.Height) * WorldUnits.PerTile;

        return new RectF(
            (mapWorldX - viewOriginX) * scale,
            (mapWorldY - viewOriginY) * scale,
            mapWorldW * scale,
            mapWorldH * scale
        );
    }

    /// <summary>Projects a world position into minimap pixel coordinates.</summary>
    /// <param name="position">The world position to project.</param>
    /// <param name="focus">The world position centered in the minimap.</param>
    /// <param name="viewPixels">The square minimap side length, in pixels.</param>
    /// <param name="zoom">The zoom level.</param>
    /// <returns>The pixel coordinates inside the minimap viewport.</returns>
    public static PointF WorldToView(WorldPosition position, WorldPosition focus, int viewPixels, int zoom)
    {
        var spanUnits = VisibleSpanTiles(zoom) * WorldUnits.PerTile;
        var scale = (float)viewPixels / spanUnits;
        var half = viewPixels * 0.5f;
        return new PointF(half + ((position.X - focus.X) * scale), half + ((position.Y - focus.Y) * scale));
    }

    /// <summary>
    /// Appends non-colour-dependent exit doorway glyphs, marks and the player's directional pointer to a draw
    /// list in 1:1 minimap pixel coordinates.
    /// </summary>
    /// <param name="builder">The draw list builder to append to.</param>
    /// <param name="playerPosition">The local player's world position.</param>
    /// <param name="playerFacing">The local player's facing direction.</param>
    /// <param name="exits">The map's exit markers.</param>
    /// <param name="viewPixels">The square minimap side length, in pixels.</param>
    /// <param name="zoom">The zoom level.</param>
    /// <param name="round">Whether the minimap is circular rather than square.</param>
    /// <param name="pixelScale">The UI pixel scale factor (>= 1).</param>
    /// <param name="marks">The people and places to mark, drawn under the player's pointer.</param>
    /// <param name="focus">The world position at the centre of the minimap; the player's when omitted.</param>
    public static void AppendMarkers(
        DrawListBuilder builder,
        WorldPosition playerPosition,
        Direction playerFacing,
        ReadOnlySpan<MinimapExit> exits,
        int viewPixels,
        int zoom,
        bool round,
        int pixelScale = 1,
        ReadOnlySpan<MinimapMark> marks = default,
        WorldPosition? focus = null
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (viewPixels <= 0)
        {
            return;
        }

        var unit = Math.Max(1, pixelScale);
        var center = viewPixels * 0.5f;
        var margin = 5f * unit;
        var maxRadius = Math.Max(0f, center - margin);
        var maxRadiusSq = maxRadius * maxRadius;
        var view = focus ?? playerPosition;

        for (var i = 0; i < exits.Length; i++)
        {
            var at = WorldToView(exits[i].Position, view, viewPixels, zoom);
            if (round)
            {
                var dx = at.X - center;
                var dy = at.Y - center;
                if ((dx * dx) + (dy * dy) > maxRadiusSq)
                {
                    continue;
                }
            }
            else if (at.X < margin || at.X > viewPixels - margin || at.Y < margin || at.Y > viewPixels - margin)
            {
                continue;
            }

            AppendExitDoorway(builder, MathF.Round(at.X), MathF.Round(at.Y), unit, i);
        }

        // A mark's shape is twice as large as the exits' pixels, so it needs more room at the edge.
        var markRadius = Math.Max(0f, center - (MinimapGlyphs.Reach * unit));
        for (var i = 0; i < marks.Length; i++)
        {
            var mark = marks[i];
            var at = WorldToView(mark.Position, view, viewPixels, zoom);
            var dx = at.X - center;
            var dy = at.Y - center;
            var reach = round ? MathF.Sqrt((dx * dx) + (dy * dy)) : MathF.Max(MathF.Abs(dx), MathF.Abs(dy));
            if (reach > markRadius)
            {
                if (!mark.PointsTheWay)
                {
                    continue;
                }

                at = new PointF(center + (dx * markRadius / reach), center + (dy * markRadius / reach));
            }

            // Sorted by kind above the exits, so the party is never hidden under a monster.
            var sort = 1_000 + ((int)mark.Kind * 500) + (i * 2);
            MinimapGlyphs.Append(builder, mark.Kind, MathF.Round(at.X), MathF.Round(at.Y), unit * 2, unit, sort);
        }

        var self = WorldToView(playerPosition, view, viewPixels, zoom);
        AppendPlayerPointer(builder, MathF.Round(self.X), MathF.Round(self.Y), playerFacing, unit);
    }

    /// <summary>How a whole map fits a picture: screen pixels per world unit and where its corner goes.</summary>
    /// <param name="mapBounds">The map's tile bounds.</param>
    /// <param name="width">The picture's width, in pixels.</param>
    /// <param name="height">The picture's height, in pixels.</param>
    public static MapFit Fit(TileRect mapBounds, int width, int height)
    {
        var worldWidth = (float)Math.Max(1, mapBounds.Width) * WorldUnits.PerTile;
        var worldHeight = (float)Math.Max(1, mapBounds.Height) * WorldUnits.PerTile;
        var scale = Math.Min(width / worldWidth, height / worldHeight);
        return new MapFit(
            (float)mapBounds.X * WorldUnits.PerTile,
            (float)mapBounds.Y * WorldUnits.PerTile,
            scale,
            (width - (worldWidth * scale)) / 2,
            (height - (worldHeight * scale)) / 2,
            worldWidth * scale,
            worldHeight * scale
        );
    }

    /// <summary>Appends the exits, marks and the player's pointer of a whole map to a draw list in pixels.</summary>
    /// <param name="builder">The draw list builder to append to.</param>
    /// <param name="fit">How the map sits in the picture.</param>
    /// <param name="playerPosition">The local player's world position.</param>
    /// <param name="playerFacing">The local player's facing direction.</param>
    /// <param name="exits">The map's exit markers.</param>
    /// <param name="pixelScale">The UI pixel scale factor (>= 1).</param>
    /// <param name="marks">The people and places to mark.</param>
    /// <param name="chosen">A place to put a frame around, such as the one the player picked.</param>
    public static void AppendMapMarkers(
        DrawListBuilder builder,
        MapFit fit,
        WorldPosition playerPosition,
        Direction playerFacing,
        ReadOnlySpan<MinimapExit> exits,
        int pixelScale,
        ReadOnlySpan<MinimapMark> marks,
        WorldPosition? chosen
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        var unit = Math.Max(1, pixelScale);

        for (var i = 0; i < exits.Length; i++)
        {
            var at = fit.ToPicture(exits[i].Position);
            AppendExitDoorway(builder, MathF.Round(at.X), MathF.Round(at.Y), unit, i);
        }

        for (var i = 0; i < marks.Length; i++)
        {
            var at = fit.ToPicture(marks[i].Position);
            var sort = 1_000 + ((int)marks[i].Kind * 500) + (i * 2);
            MinimapGlyphs.Append(builder, marks[i].Kind, MathF.Round(at.X), MathF.Round(at.Y), unit * 2, unit, sort);
        }

        if (chosen is { } place)
        {
            var at = fit.ToPicture(place);
            var x = MathF.Round(at.X);
            var y = MathF.Round(at.Y);
            float half = 11 * unit;
            float thick = 2 * unit;
            foreach (
                var side in (ReadOnlySpan<RectF>)
                    [
                        new RectF(x - half, y - half, half * 2, thick),
                        new RectF(x - half, y + half - thick, half * 2, thick),
                        new RectF(x - half, y - half, thick, half * 2),
                        new RectF(x + half - thick, y - half, thick, half * 2),
                    ]
            )
            {
                builder.Add(new DrawQuad(side, PlayerFillColor, SceneLayers.Overlays, 90_000));
            }
        }

        var self = fit.ToPicture(playerPosition);
        AppendPlayerPointer(builder, MathF.Round(self.X), MathF.Round(self.Y), playerFacing, unit);
    }

    // Hollow doorway arch glyph (distinct from the pointed player arrow even in monochrome).
    private static void AppendExitDoorway(DrawListBuilder builder, float cx, float cy, int u, int order)
    {
        var sort = order * 4;
        builder.Add(
            new DrawQuad(new RectF(cx - (4 * u), cy - (4 * u), 9 * u, 9 * u), OutlineColor, SceneLayers.Overlays, sort)
        );
        builder.Add(
            new DrawQuad(
                new RectF(cx - (3 * u), cy - (3 * u), 7 * u, 7 * u),
                ExitArchColor,
                SceneLayers.Overlays,
                sort + 1
            )
        );
        builder.Add(
            new DrawQuad(
                new RectF(cx - (1 * u), cy - (1 * u), 3 * u, 5 * u),
                ExitOpeningColor,
                SceneLayers.Overlays,
                sort + 2
            )
        );
    }

    // Directional chevron/pointer glyph showing both who the player is and which way they face.
    private static void AppendPlayerPointer(DrawListBuilder builder, float cx, float cy, Direction facing, int u)
    {
        const int BaseSort = 100_000;
        var dir = facing == Direction.None ? Direction.Down : facing;
        (var tipX, var tipY, var tipW, var tipH) = dir switch
        {
            Direction.Up => (-1, -5, 3, 3),
            Direction.Right => (3, -1, 3, 3),
            Direction.Left => (-5, -1, 3, 3),
            _ => (-1, 3, 3, 3),
        };

        // Dark outer outline for body and directional nose.
        builder.Add(
            new DrawQuad(
                new RectF(cx - (3 * u), cy - (3 * u), 7 * u, 7 * u),
                OutlineColor,
                SceneLayers.Overlays,
                BaseSort
            )
        );
        builder.Add(
            new DrawQuad(
                new RectF(cx + ((tipX - 1) * u), cy + ((tipY - 1) * u), (tipW + 2) * u, (tipH + 2) * u),
                OutlineColor,
                SceneLayers.Overlays,
                BaseSort + 1
            )
        );

        // Bright core + directional nose tip.
        builder.Add(
            new DrawQuad(
                new RectF(cx - (2 * u), cy - (2 * u), 5 * u, 5 * u),
                PlayerAccentColor,
                SceneLayers.Overlays,
                BaseSort + 2
            )
        );
        builder.Add(
            new DrawQuad(
                new RectF(cx - (1 * u), cy - (1 * u), 3 * u, 3 * u),
                PlayerFillColor,
                SceneLayers.Overlays,
                BaseSort + 3
            )
        );
        builder.Add(
            new DrawQuad(
                new RectF(cx + (tipX * u), cy + (tipY * u), tipW * u, tipH * u),
                PlayerFillColor,
                SceneLayers.Overlays,
                BaseSort + 4
            )
        );
    }
}
