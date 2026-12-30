using System.Collections.Immutable;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.DrawLists;

namespace CryBits.Editor.Panels.Maps;

// What the canvas draws over the tiles.
public sealed partial class MapCanvasView
{
    // The sky and the dark as players see them, standing still.
    private ImmutableArray<DrawCommand> Atmosphere(MapContent map)
    {
        var environment = map.Definition.Environment;
        var view = Viewport.Camera.VisibleWorld;
        var pixel = Math.Max(1, _scene.Chunks.ToWorldUnits(1));
        var builder = new DrawListBuilder();
        if (environment.FogTexture is { } fog && _draft.Assets.TryGet(fog, out var picture))
        {
            WeatherField.AddFog(
                builder,
                view,
                pixel,
                fog,
                picture.Width,
                picture.Height,
                environment.FogOpacity / 100f,
                0
            );
        }

        var darkness = environment.Darkness;
        if (
            !environment.Indoors
            && environment.Weather is { } id
            && _draft.Definitions.Weathers.TryGet(id, out var weather)
        )
        {
            if (weather.FogPicture is { } mist && _draft.Assets.TryGet(mist, out var drawn))
            {
                WeatherField.AddFog(
                    builder,
                    view,
                    pixel,
                    mist,
                    drawn.Width,
                    drawn.Height,
                    weather.FogOpacity / 100f,
                    0
                );
            }

            WeatherField.AddParticles(builder, view, pixel, weather, seconds: 0, amount: 1);
            darkness = 100 - ((100 - darkness) * (100 - weather.Darkness) / 100);
        }

        if (darkness > 0)
        {
            _lightField.Add(
                builder,
                view,
                WorldUnits.PerTile / 4,
                LightField.Darkness(darkness),
                LightSource.FromTiles(map),
                tick: 0
            );
        }

        return builder.Build().Items;
    }

    /// <summary>What the tiles do not show: characters, warps, the player start and blocked tiles.</summary>
    private IEnumerable<DrawCommand> Overlay(MapContent map)
    {
        if (ShowLighting)
        {
            foreach (var command in Atmosphere(map))
            {
                yield return command;
            }
        }

        if (ShowCollision || _editor.ActiveTool == MapToolKind.Collision)
        {
            foreach (var chunk in map.Chunks.Values)
            {
                var origin = chunk.Coord.ToTileRect();
                for (var index = 0; index < TileLayer.Length; index++)
                {
                    var x = index % ChunkCoord.SizeInTiles;
                    var y = index / ChunkCoord.SizeInTiles;
                    if (chunk.Collision.IsBlocked(x, y))
                    {
                        yield return Marker(new TilePosition(origin.X + x, origin.Y + y), new Rgba(230, 70, 60, 110));
                    }
                }
            }
        }

        if (ShowGrid)
        {
            foreach (var command in Grid(map))
            {
                yield return command;
            }
        }

        foreach (var command in Floors(map))
        {
            yield return command;
        }

        foreach (var area in map.Definition.Areas)
        {
            var color = area.Kind switch
            {
                MapAreaKind.Warp => new Rgba(70, 140, 255, 70),
                MapAreaKind.Event => new Rgba(255, 170, 40, 70),
                MapAreaKind.Indoors => new Rgba(190, 130, 255, 70),
                _ => new Rgba(80, 220, 120, 70),
            };
            yield return new DrawQuad(
                RectF.FromWorld(area.Rect.X, area.Rect.Y, area.Rect.Width, area.Rect.Height),
                color,
                SceneLayers.Overlays,
                area.Rect.Y
            );
        }

        foreach (var warp in map.Definition.Warps)
        {
            yield return Marker(warp.From, new Rgba(70, 140, 255, 150));
        }

        foreach (var spawn in map.Definition.Spawns)
        {
            yield return Marker(spawn.Position, new Rgba(80, 230, 120, 150));
        }

        foreach (var placed in map.Definition.Events)
        {
            var look =
                _draft.Definitions.Events.TryGet(placed.Event, out var definition) && definition.Pages.Length > 0
                    ? definition.Pages[0].Picture
                    : AssetId.Empty;
            if (look.IsEmpty || !_draft.Assets.TryGet(look, out var picture))
            {
                yield return Marker(placed.Position, new Rgba(255, 120, 200, 170));
                continue;
            }

            var at = placed.Position.ToWorld();
            yield return new DrawSprite(
                look,
                RectF.FromWorld(
                    at.X,
                    at.Y,
                    _scene.Chunks.ToWorldUnits(picture.Width),
                    _scene.Chunks.ToWorldUnits(picture.Height)
                ),
                new RectF(0, 0, picture.Width, picture.Height),
                SceneLayers.Characters,
                at.Y,
                Rgba.White,
                SpriteFlip.None
            );
        }

        foreach (var placement in map.Definition.Npcs)
        {
            if (
                !_draft.Definitions.Npcs.TryGet(placement.Npc, out var npc)
                || !_draft.Assets.TryGet(npc.Sprite, out var sprite)
            )
            {
                yield return Marker(placement.Position, new Rgba(255, 190, 40, 180));
                continue;
            }

            // A sheet shows its standing frame facing down; any other image is shown whole.
            var frame = sprite.Frames.Length == 12 ? sprite.Frames[6] : default;
            var source =
                sprite.Frames.Length == 12
                    ? new RectF(frame.X, frame.Y, frame.Width, frame.Height)
                    : new RectF(0, 0, sprite.Width, sprite.Height);
            var world = placement.Position.ToWorld();
            yield return new DrawSprite(
                npc.Sprite,
                RectF.FromWorld(
                    world.X,
                    world.Y,
                    _scene.Chunks.ToWorldUnits((int)source.Width),
                    _scene.Chunks.ToWorldUnits((int)source.Height)
                ),
                source,
                SceneLayers.Characters,
                world.Y,
                Rgba.White,
                SpriteFlip.None
            );
        }
    }

    // One screen pixel wide at every zoom.
    private IEnumerable<DrawCommand> Grid(MapContent map)
    {
        var camera = Viewport.Camera;
        var pixel = Math.Max(1, camera.ZoomDenominator / camera.ZoomNumerator);
        var bounds = map.Definition.Bounds;
        var (left, top) = (bounds.X * WorldUnits.PerTile, bounds.Y * WorldUnits.PerTile);
        var (width, height) = (bounds.Width * WorldUnits.PerTile, bounds.Height * WorldUnits.PerTile);
        var color = new Rgba(0, 0, 0, 90);
        for (var x = 0; x <= bounds.Width; x++)
        {
            var at = left + (x * WorldUnits.PerTile);
            yield return new DrawQuad(RectF.FromWorld(at, top, pixel, height), color, SceneLayers.Overlays, top);
        }

        for (var y = 0; y <= bounds.Height; y++)
        {
            var at = top + (y * WorldUnits.PerTile);
            yield return new DrawQuad(RectF.FromWorld(left, at, width, pixel), color, SceneLayers.Overlays, top);
        }
    }

    // A bridge is shaded with a rail on two sides; stairs are three steps. Shape tells them apart, not only colour.
    private static IEnumerable<DrawCommand> Floors(MapContent map)
    {
        foreach (var chunk in map.Chunks.Values)
        {
            var origin = chunk.Coord.ToTileRect();
            foreach (var (index, attribute) in chunk.SortedAttributes)
            {
                var tile = new TilePosition(
                    origin.X + (index % ChunkCoord.SizeInTiles),
                    origin.Y + (index / ChunkCoord.SizeInTiles)
                );
                var at = tile.ToWorld();
                if (attribute.Bridge)
                {
                    yield return Marker(tile, new Rgba(255, 190, 60, 70));
                    yield return Bar(at.X, at.Y, new Rgba(255, 190, 60, 220));
                    yield return Bar(
                        at.X,
                        at.Y + WorldUnits.PerTile - (WorldUnits.PerTile / 8),
                        new Rgba(255, 190, 60, 220)
                    );
                }

                if (attribute.Stairs)
                {
                    for (var step = 0; step < 3; step++)
                    {
                        yield return Bar(
                            at.X,
                            at.Y + (step * WorldUnits.PerTile / 3) + (WorldUnits.PerTile / 12),
                            new Rgba(255, 255, 255, 200)
                        );
                    }
                }
            }
        }

        static DrawQuad Bar(int x, int y, Rgba color) =>
            new(RectF.FromWorld(x, y, WorldUnits.PerTile, WorldUnits.PerTile / 8), color, SceneLayers.Overlays, y + 1);
    }

    private static DrawQuad Marker(TilePosition tile, Rgba color)
    {
        var world = tile.ToWorld();
        return new DrawQuad(
            RectF.FromWorld(world.X, world.Y, WorldUnits.PerTile, WorldUnits.PerTile),
            color,
            SceneLayers.Overlays,
            world.Y
        );
    }
}
