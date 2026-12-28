using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Editor.Panels.Animations;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Effects;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;

namespace CryBits.Editor.Panels.Effects;

/// <summary>How the game is made to play the effect.</summary>
public enum EffectPlayAs
{
    /// <summary>One time, as a hit or a cast.</summary>
    Once = 0,

    /// <summary>Over and over while something lasts, as a status or a spell being prepared.</summary>
    Lasting = 1,

    /// <summary>Around a shot that flies to the other character.</summary>
    Shot = 2,
}

/// <summary>What is behind the characters.</summary>
public enum EffectBackground
{
    /// <summary>Grass by day.</summary>
    Day = 0,

    /// <summary>A pale floor.</summary>
    Light = 1,

    /// <summary>A dark floor, without night.</summary>
    Dark = 2,

    /// <summary>Night, where the lights of effects show.</summary>
    Night = 3,

    /// <summary>Where a new character starts in the game.</summary>
    Map = 4,
}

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

/// <summary>
/// Two characters and an effect at one moment, drawn by the code the game draws it with. The same
/// effect, options and moment always give the same picture.
/// </summary>
public static class EffectScene
{
    private const double StepMs = 1000d / 60;
    private const int Apart = 2;
    private const int HeldMs = 2000;
    private const int FlightMs = 600;

    private static readonly EntityKey Caster = new(new Guid("e27f0000-0000-4000-8000-0000000c0001"));
    private static readonly EntityKey Other = new(new Guid("e27f0000-0000-4000-8000-0000000c0002"));

    /// <summary>How long one play takes, from the start until the last thing is gone.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="playAs">How it plays.</param>
    public static int LengthMs(VisualEffectDefinition effect, EffectPlayAs playAs)
    {
        ArgumentNullException.ThrowIfNull(effect);
        var own = Math.Max(effect.DurationMs, Math.Max(effect.HitStopMs, effect.VictimFlashMs));
        return Math.Max(
            500,
            playAs switch
            {
                EffectPlayAs.Lasting => HeldMs + effect.DurationMs,
                EffectPlayAs.Shot => FlightMs + effect.DurationMs,
                _ => own,
            }
        );
    }

    /// <summary>Draws the preview at a moment.</summary>
    /// <param name="content">The game being edited, for its pictures.</param>
    /// <param name="effect">The effect.</param>
    /// <param name="options">How to show it.</param>
    /// <param name="milliseconds">How long since it started.</param>
    /// <param name="zoom">Screen pixels for one art pixel.</param>
    /// <param name="width">The width of the picture in screen pixels.</param>
    /// <param name="height">The height of the picture in screen pixels.</param>
    /// <param name="gate">Keeps screen flashes apart; a used one shows no flash.</param>
    /// <param name="maps">Draws the map behind, when that is the background.</param>
    public static (DrawList DrawList, CameraView Camera) Build(
        ContentSnapshot content,
        VisualEffectDefinition effect,
        EffectSceneOptions options,
        double milliseconds,
        int zoom,
        int width,
        int height,
        FlashGate? gate = null,
        MapSceneBuilder? maps = null
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentNullException.ThrowIfNull(options);

        var tile = WorldUnits.PerTile;
        var pixel = Math.Max(1, tile / Math.Max(1, content.Rules.TileSize));
        var (across, down) = options.Facing switch
        {
            Direction.Up => (0, -1),
            Direction.Down => (0, 1),
            Direction.Left => (-1, 0),
            _ => (1, 0),
        };
        var classDefinition = content.Definitions.Classes.Items.FirstOrDefault();
        var map =
            options.Background == EffectBackground.Map
            && maps is not null
            && classDefinition is not null
            && content.Maps.TryGet(classDefinition.StartMap, out var start)
                ? start
                : null;
        var from = map?.Definition.Spawns is [var spawn, ..]
            ? new WorldPosition((spawn.Position.X * tile) + (tile / 2), (spawn.Position.Y * tile) + (tile / 2))
            : new WorldPosition(0, 0);
        var to = new WorldPosition(from.X + (across * Apart * tile), from.Y + (down * Apart * tile));
        var back = Opposite(options.Facing);

        var casterSprite = Sheet(content, classDefinition?.Sprite);
        var otherSprite = content
            .Definitions.Npcs.Items.Select(npc => Sheet(content, npc.Sprite))
            .FirstOrDefault(static sheet => sheet is not null)
            ?? casterSprite;
        var casterAt = Anchors(from, casterSprite, pixel, options.Facing);
        var otherAt = Anchors(to, otherSprite, pixel, back);

        // What the effect happens to, and who did it.
        var (subject, subjectAt) = options.OnSelf ? (Caster, casterAt) : (Other, otherAt);
        var (source, sourceAt) = options.OnSelf ? (default(EntityKey), (VisualAnchors?)null) : (Caster, casterAt);
        VisualAnchors? Locate(EntityKey key) =>
            key == Caster ? casterAt
            : key == Other ? otherAt
            : null;

        var stage = new VisualStage
        {
            Viewer = subject,
            ReduceFlashing = options.ReduceFlashing,
            Gate = gate ?? new FlashGate(),
        };
        var feel = new HitFeel { ReduceFlashing = options.ReduceFlashing };
        var seed = VisualStage.SeedFor(subjectAt.Feet, 1);
        milliseconds = Math.Max(0, milliseconds);

        switch (options.PlayAs)
        {
            case EffectPlayAs.Once:
                stage.Start(effect, seed, subject, subjectAt, source, sourceAt);
                stage.Advance(milliseconds / 1000, Locate);
                if (options.OnSelf)
                {
                    feel.Flash(effect, subject);
                }
                else
                {
                    feel.Strike(effect, Other, otherAt.Feet, Caster, casterAt.Feet, pixel);
                }

                feel.Advance(milliseconds / 1000);
                break;

            default:
                var shot = options.PlayAs == EffectPlayAs.Shot;
                var lasts = shot ? FlightMs : HeldMs;
                var key = new VisualHoldKey(subject, effect.Id.Value);
                var (driftX, driftY) = shot
                    ? ((to.X - from.X) / (double)FlightMs, (to.Y - from.Y) / (double)FlightMs)
                    : (0d, 0d);
                for (var age = 0d; ; age += StepMs)
                {
                    var step = Math.Min(StepMs, milliseconds - age);
                    if (age < lasts)
                    {
                        var at = subjectAt;
                        if (shot)
                        {
                            // A shot flies at the height of the body.
                            var flown = new WorldPosition(
                                casterAt.Center.X + (int)(driftX * age),
                                casterAt.Center.Y + (int)(driftY * age)
                            );
                            at = new VisualAnchors(flown, flown, flown)
                            {
                                Angle = VisualAnchors.AngleOf(options.Facing),
                            };
                        }

                        stage.Hold(key, effect, at, driftX, driftY);
                    }

                    stage.ReleaseUnheld();
                    if (step <= 0)
                    {
                        break;
                    }

                    stage.Advance(step / 1000, Locate);
                }

                break;
        }

        var (shakeX, shakeY) = stage.Shake(pixel);
        var middle = ((from.X + to.X) / 2, ((from.Y + to.Y) / 2) - (tile / 2));
        var camera = new CameraView(
            middle.Item1 - (int)((long)width * pixel / zoom / 2) + shakeX,
            middle.Item2 - (int)((long)height * pixel / zoom / 2) + shakeY,
            zoom,
            pixel,
            width,
            height
        );

        var view = camera.VisibleWorld;
        var area = new RectF(view.X, view.Y, view.Width, view.Height);
        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(camera));
        AddGround(builder, view, options.Background);
        if (map is not null)
        {
            foreach (var entry in map.Definition.Chunks.All)
            {
                if (map.TryGetChunk(entry.Coord, out _))
                {
                    var chunk = maps!.GetChunk(map, content.Revision, entry.Coord);
                    builder.AddRange(chunk.Ground);
                    builder.AddRange(chunk.Fringe);
                }
            }
        }

        // Legs stop with the hit, as they do in the game.
        var stopped = Math.Min(milliseconds, options.OnSelf ? 0 : effect.HitStopMs);
        var clock = (ulong)((milliseconds - stopped) * TickRate.DefaultHertz / 1000);
        AddCharacter(builder, content, classDefinition, casterSprite, from, options.Facing, clock, pixel, default, 0);
        if (!options.OnSelf)
        {
            AddCharacter(
                builder,
                content,
                null,
                otherSprite,
                to,
                back,
                clock,
                pixel,
                feel.Push(Other),
                feel.FlashOf(Other)
            );
        }

        stage.Draw(builder, pixel, content.Assets, area);

        if (options.Background == EffectBackground.Night)
        {
            List<LightSource> lights = [];
            stage.AddLights(lights);
            new LightField().Add(
                builder,
                view,
                tile / 4,
                LightField.Darkness(80),
                lights,
                (ulong)(milliseconds * TickRate.DefaultHertz / 1000)
            );
        }

        if (stage.Flash() is { } flash)
        {
            builder.Add(new DrawQuad(area, flash, SceneLayers.Flash, 0));
        }

        return (builder.Build(), camera);
    }

    private static Direction Opposite(Direction facing) =>
        facing switch
        {
            Direction.Up => Direction.Down,
            Direction.Down => Direction.Up,
            Direction.Left => Direction.Right,
            _ => Direction.Left,
        };

    private static AssetDescriptor? Sheet(ContentSnapshot content, AssetId? id) =>
        id is { } wanted && content.Assets.TryGet(wanted, out var asset) && asset.SpriteSheet is not null
            ? asset
            : null;

    private static VisualAnchors Anchors(WorldPosition feet, AssetDescriptor? sheet, int pixel, Direction facing) =>
        VisualAnchors.Standing(feet, (sheet is null || sheet.PivotY <= 0 ? 24 : sheet.PivotY) * pixel) with
        {
            Angle = VisualAnchors.AngleOf(facing),
        };

    private static void AddGround(DrawListBuilder into, WorldBounds view, EffectBackground background)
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

    private static void AddCharacter(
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
        var elapsed = (ulong)Rendering.SheetPreviewControl.Elapsed(body, idle!, (long)clock);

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
