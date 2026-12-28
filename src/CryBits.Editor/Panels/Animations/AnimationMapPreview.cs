using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Rendering;
using CryBits.Editor.Skia;
using CryBits.Rendering.Animation;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Text;

namespace CryBits.Editor.Panels.Animations;

/// <summary>
/// The character playing the chosen animation on one of the game's maps, at the size it has in the
/// game. A walking or running character crosses the ground at the game's speed, so sliding feet show.
/// </summary>
public sealed class AnimationMapPreview : IMapCanvasSource
{
    private readonly EditorAssetImageSource _images;
    private readonly MapViewport _viewport = new(640, 360, default);
    private MapCanvasSceneBuilder _scene = new(AssetCatalog.Empty);
    private ContentSnapshot? _game;
    private MapContent? _map;
    private AssetDescriptor? _body;
    private IReadOnlyList<PreviewLayer> _layers = [];
    private string? _animation;
    private int _direction;
    private long _tick;
    private bool _placed;

    internal AnimationMapPreview(EditorAssetImageSource images)
    {
        _images = images;
    }

    /// <inheritdoc />
    public SkiaMapRenderer Renderer =>
        field ??= new SkiaMapRenderer(new SkiaImageCache(_images, new SkiaImageFactory()), FontAtlasCatalog.Empty);

    /// <inheritdoc />
    public event EventHandler? FrameInvalidated;

    /// <summary>Where the character stands.</summary>
    public TilePosition At { get; private set; }

    /// <summary>Follows the game being edited and the map chosen to stand on.</summary>
    internal void Open(ContentSnapshot? game, MapId map)
    {
        var previous = _map?.Definition.Id;
        _game = game;
        _map = null;
        if (game is not null)
        {
            game.Maps.TryGet(map, out _map);
            _scene = new MapCanvasSceneBuilder(game.Assets, game.Rules.TileSize);
            _viewport.SetTileSize(game.Rules.TileSize);
        }

        if (_map is not null && (!_placed || previous != _map.Definition.Id))
        {
            var bounds = _map.Definition.Bounds;
            _viewport.SetBounds(bounds);
            At = _map.Definition.Spawns is [var spawn, ..]
                ? spawn.Position
                : new TilePosition(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2));
            _placed = false;
        }

        Invalidate();
    }

    /// <summary>Takes what to show now.</summary>
    internal void Show(
        AssetDescriptor? body,
        IReadOnlyList<PreviewLayer> layers,
        string? animation,
        int direction,
        long tick
    )
    {
        (_body, _layers, _animation, _direction, _tick) = (body, layers, animation, direction, tick);
        Invalidate();
    }

    /// <inheritdoc />
    public MapCanvasFrame? BuildFrame(int width, int height)
    {
        _viewport.Resize(width, height);
        if (_map is null || _game is null)
        {
            return null;
        }

        if (!_placed)
        {
            // Twice the art, as a game window shows it.
            while (_viewport.Zoom < 2 && _viewport.ZoomBy(1, width / 2, height / 2)) { }

            _viewport.CenterOn(At);
            _placed = true;
        }

        return _scene.Build(_map, _game.Revision, _viewport.Camera, Character());
    }

    /// <summary>The character's pictures on the map.</summary>
    public IEnumerable<DrawCommand> Character()
    {
        if (
            _game is null
            || _body?.SpriteSheet is not { } sheet
            || _animation is null
            || !sheet.TryGetAnimation(_animation, out var clip)
        )
        {
            yield break;
        }

        var direction = Math.Clamp(_direction, 0, (int)sheet.Directions - 1);
        var walking = _animation is "walk" or "run";
        var stand = At.ToWorld();
        var (x, y) = (stand.X + (WorldUnits.PerTile / 2), stand.Y + (WorldUnits.PerTile / 2));
        var travelled = 0L;
        if (walking)
        {
            var speed =
                _animation == "run" ? _game.Rules.Movement.RunUnitsPerTick : _game.Rules.Movement.WalkUnitsPerTick;
            travelled = _tick * speed;
            // Four tiles the way it faces, then again.
            var along = (int)(travelled % (4 * WorldUnits.PerTile)) - (2 * WorldUnits.PerTile);
            var (across, down) = Heading(sheet.Directions, direction);
            x += along * across;
            y += along * down;
        }

        var elapsed = (ulong)SheetPreviewControl.Elapsed(_body, clip!, _tick);
        var pixel = _scene.Chunks.ToWorldUnits(1);
        var order = 0;
        foreach (var placed in LayerPreview.Place(_body, _layers, _animation, direction, Picture))
        {
            var tint = placed.Layer.Layer.Tint;
            yield return new DrawSprite(
                placed.Layer.Asset.Id,
                RectF.FromWorld(
                    x + ((placed.X - _body.PivotX) * pixel),
                    y + ((placed.Y - _body.PivotY) * pixel),
                    placed.Frame.Width * pixel,
                    placed.Frame.Height * pixel
                ),
                new RectF(placed.Frame.X, placed.Frame.Y, placed.Frame.Width, placed.Frame.Height),
                SceneLayers.Characters,
                y + order++,
                tint is { } colour ? new Rgba(colour.R, colour.G, colour.B, colour.A) : Rgba.White,
                placed.Frame.Mirrored ? SpriteFlip.Horizontal : SpriteFlip.None
            );
        }

        // As in the game, feet step with the ground covered and everything else with the clock.
        int Picture(AssetDescriptor asset, SpriteSheetAnimation played, int row)
        {
            if (!walking)
            {
                return CharacterAnimationPlayer.PictureAt(asset, played, row, elapsed);
            }

            var count = played.FramesPerDirection(asset.SpriteSheet!.Directions);
            var width = asset.Frames[played.FrameIndices[row * count]].Width;
            return (int)(travelled / Math.Max(1, width * pixel / 2) % count);
        }
    }

    /// <inheritdoc />
    public void SelectTile(int screenX, int screenY)
    {
        At = _viewport.ScreenToTile(screenX, screenY);
        Invalidate();
    }

    /// <inheritdoc />
    public bool ApplyToolAt(int screenX, int screenY, bool beginStroke) => false;

    /// <inheritdoc />
    public void PanByScreen(int deltaX, int deltaY)
    {
        _viewport.PanByScreen(deltaX, deltaY);
        Invalidate();
    }

    /// <inheritdoc />
    public void ZoomAt(int screenX, int screenY, int direction)
    {
        if (_viewport.ZoomBy(direction, screenX, screenY))
        {
            Invalidate();
        }
    }

    private void Invalidate() => FrameInvalidated?.Invoke(this, EventArgs.Empty);

    private static (int Across, int Down) Heading(SpriteSheetDirections directions, int direction) =>
        directions switch
        {
            SpriteSheetDirections.Four => direction switch
            {
                0 => (0, -1),
                1 => (1, 0),
                3 => (-1, 0),
                _ => (0, 1),
            },
            SpriteSheetDirections.Eight => direction switch
            {
                0 => (0, -1),
                1 => (1, -1),
                2 => (1, 0),
                3 => (1, 1),
                4 => (0, 1),
                5 => (-1, 1),
                6 => (-1, 0),
                _ => (-1, -1),
            },
            _ => (0, 1),
        };
}
