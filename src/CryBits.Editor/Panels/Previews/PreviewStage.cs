using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Effects;
using CryBits.Editor.Rendering;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Effects;
using CryBits.Rendering.Map;

namespace CryBits.Editor.Panels.Previews;

/// <summary>What previews put on the screen around the thing shown: ground, maps and characters.</summary>
internal static class PreviewStage
{
    /// <summary>The map where new characters start, if the game has one.</summary>
    internal static MapContent? StartMap(ContentSnapshot content) =>
        content.Definitions.Classes.Items.FirstOrDefault() is { } hero
        && content.Maps.TryGet(hero.StartMap, out var map)
            ? map
            : null;

    /// <summary>The middle of the first place characters start at, or of the map.</summary>
    internal static WorldPosition Start(MapContent map)
    {
        var bounds = map.Definition.Bounds;
        var at = map.Definition.Spawns is [var spawn, ..]
            ? spawn.Position
            : new TilePosition(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2));
        return at.ToWorldCenter();
    }

    /// <summary>Draws every chunk of a map.</summary>
    internal static void AddMap(DrawListBuilder into, ContentSnapshot content, MapContent map, MapSceneBuilder maps)
    {
        foreach (var entry in map.Definition.Chunks.All)
        {
            if (map.TryGetChunk(entry.Coord, out _))
            {
                var chunk = maps.GetChunk(map, content.Revision, entry.Coord);
                into.AddRange(chunk.Ground);
                into.AddRange(chunk.Fringe);
            }
        }
    }

    internal static AssetDescriptor? Sheet(ContentSnapshot content, AssetId? id) =>
        id is { } wanted && content.Assets.TryGet(wanted, out var asset) && asset.SpriteSheet is not null
            ? asset
            : null;

    internal static VisualAnchors Anchors(WorldPosition feet, AssetDescriptor? sheet, int pixel, Direction facing) =>
        VisualAnchors.Standing(feet, (sheet is null || sheet.PivotY <= 0 ? 24 : sheet.PivotY) * pixel) with
        {
            Angle = VisualAnchors.AngleOf(facing),
        };

    internal static void AddGround(DrawListBuilder into, WorldBounds view, EffectBackground background)
    {
        var (one, two) = background switch
        {
            EffectBackground.Light => (new Rgba(214, 214, 208, 255), new Rgba(202, 202, 196, 255)),
            EffectBackground.Dark => (new Rgba(38, 40, 48, 255), new Rgba(46, 48, 58, 255)),
            _ => (new Rgba(92, 140, 72, 255), new Rgba(100, 150, 78, 255)),
        };
        var tile = WorldUnits.PerTile;
        static int Floor(int value, int size) => (int)Math.Floor(value / (double)size);
        for (var y = Floor(view.Y, tile); y * tile < view.Bottom; y++)
        {
            for (var x = Floor(view.X, tile); x * tile < view.Right; x++)
            {
                into.Add(
                    new DrawQuad(
                        new RectF(x * tile, y * tile, tile, tile),
                        ((x + y) & 1) == 0 ? one : two,
                        SceneLayers.Ground,
                        0
                    )
                );
            }
        }
    }

    internal static void AddCharacter(
        DrawListBuilder into,
        ContentSnapshot content,
        ClassDefinition? dressed,
        AssetDescriptor? body,
        WorldPosition feet,
        Direction facing,
        ulong clock,
        int pixel,
        (int X, int Y) push,
        byte flash
    )
    {
        var (x, y) = (feet.X + push.X, feet.Y + push.Y);
        if (body?.SpriteSheet is not { } sheet || !sheet.TryGetAnimation("idle", out var idle))
        {
            // A game without pictures yet still shows where the characters are.
            into.Add(
                new DrawQuad(
                    new RectF(x - (8 * pixel), y - (24 * pixel), 16 * pixel, 24 * pixel),
                    flash > 127 ? Rgba.White : new Rgba(150, 120, 100, 255),
                    SceneLayers.Characters,
                    y
                )
            );
            return;
        }

        var direction = sheet.Directions switch
        {
            SpriteSheetDirections.Four => facing switch
            {
                Direction.Up => 0,
                Direction.Right => 1,
                Direction.Left => 3,
                _ => 2,
            },
            SpriteSheetDirections.Eight => facing switch
            {
                Direction.Up => 0,
                Direction.Right => 2,
                Direction.Left => 6,
                _ => 4,
            },
            _ => 0,
        };
        var layers = LayerPreview
            .Dress(body.Id, dressed?.Looks.FirstOrDefault(), [])
            .Select(layer =>
                content.Assets.TryGet(layer.Sheet, out var asset) ? new PreviewLayer(null, asset, layer) : null
            )
            .OfType<PreviewLayer>()
            .ToArray();
        var elapsed = (ulong)SheetPreviewControl.Elapsed(body, idle!, (long)clock);

        var order = 0;
        foreach (
            var placed in LayerPreview.Place(body, layers, "idle", direction, (asset, played, row) =>
                CryBits.Rendering.Animation.CharacterAnimationPlayer.PictureAt(asset, played, row, elapsed)
            )
        )
        {
            var tint = placed.Layer.Layer.Tint;
            var sprite = new DrawSprite(
                placed.Layer.Asset.Id,
                new RectF(
                    x + ((placed.X - body.PivotX) * pixel),
                    y + ((placed.Y - body.PivotY) * pixel),
                    placed.Frame.Width * pixel,
                    placed.Frame.Height * pixel
                ),
                new RectF(placed.Frame.X, placed.Frame.Y, placed.Frame.Width, placed.Frame.Height),
                SceneLayers.Characters,
                y + order++,
                tint is { } colour ? new Rgba(colour.R, colour.G, colour.B, colour.A) : Rgba.White,
                placed.Frame.Mirrored ? SpriteFlip.Horizontal : SpriteFlip.None
            );
            into.Add(sprite);
            if (flash > 0)
            {
                into.Add(sprite with { Tint = new Rgba(255, 255, 255, flash), Additive = true });
            }
        }
    }
}
