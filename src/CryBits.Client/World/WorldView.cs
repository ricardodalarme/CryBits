using CryBits.Rendering.Assets;
using CryBits.Client.Runtime.Events;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.MonoGame;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Text;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.Host.World;

/// <summary>Draws the map and the replicated entities with a camera that follows the player.</summary>
internal sealed partial class WorldView : IDisposable
{

    private readonly ContentSnapshot _content;
    private readonly ReplicaWorld _replica;
    private readonly SceneBuilder _scenes;
    private readonly SpriteBatch _batch;
    private readonly SpriteBatchAdapter _adapter;
    private readonly TextureCache _textures;
    private readonly MonoGameRenderer _renderer;
    private readonly Dictionary<EntityKey, (double X, double Y)> _shown = [];
    private readonly ClientEventReader _events;
    private readonly WorldLabels _labels;

    public WorldView(
        GraphicsDevice device,
        IAssetImageSource images,
        ContentSnapshot content,
        ReplicaWorld replica,
        ClientEventStream events,
        string fontFolder)
    {
        var (font, page) = LoadFont(device, fontFolder);
        _labels = new WorldLabels(FontPage, font.LineHeight);
        _events = events.Subscribe();
        images = new WithFontPage(images, page);
        _content = content;
        _replica = replica;
        _scenes = new SceneBuilder(new MapSceneBuilder(content.Assets, content.Rules.TileSize), content.Assets);
        _batch = new SpriteBatch(device);
        _adapter = new SpriteBatchAdapter(_batch);
        _textures = new TextureCache(images, new MonoGameTextureFactory(device));
        _textures.Activate(content.Revision);
        _renderer = new MonoGameRenderer(_adapter, _textures, new GraphicsState(device), new FontAtlasCatalog([font]));
    }

    /// <summary>Eases every entity toward its last replicated position.</summary>
    public void Update(double seconds, EntityKey player)
    {
        _labels.Update(seconds);
        while (_events.TryRead(out ClientEvent raised))
        {
            Feedback.Show(_labels, raised, player);
        }

        var blend = Math.Min(1.0, seconds * 15.0);
        foreach (ReplicaEntity entity in _replica.Entities)
        {
            WorldPosition target = entity.Position.World;
            if (!_shown.TryGetValue(entity.Key, out var at)
                || Math.Abs(target.X - at.X) > 3072
                || Math.Abs(target.Y - at.Y) > 3072)
            {
                at = (target.X, target.Y);
            }

            _shown[entity.Key] = (at.X + ((target.X - at.X) * blend), at.Y + ((target.Y - at.Y) * blend));
        }
    }

    public void Draw(MapContent map, EntityKey player, int width, int height)
    {
        var scale = Display.WorldScale(width, height, _content.Rules.TileSize);
        CameraView camera = Camera(player, width, height, scale);

        var overlays = new DrawListBuilder();
        foreach (ReplicaEntity entity in _replica.Entities)
        {
            // Ground items carry no appearance; they show their item's icon.
            if (entity.GroundItem is { } ground
                && !entity.Appearance.HasSprite
                && _content.Definitions.Items.TryGet(ground.Item, out var item))
            {
                WorldPosition at = Placement(entity);
                overlays.Add(new DrawSprite(
                    item.Icon,
                    new RectF(at.X - 384, at.Y - 384, 768, 768),
                    null,
                    SceneLayers.GroundEntities,
                    at.Y,
                    Rgba.White,
                    SpriteFlip.None));
            }
        }

        SceneFrame frame = _scenes.Build(new SceneBuildRequest
        {
            Map = map,
            Revision = _content.Revision,
            Camera = camera,
            Replica = _replica,
            Placement = Placement,
            Overlays = overlays.Build(),
        });
        _renderer.Draw(frame);
        DrawLabels(camera, player, width, height);
    }

    /// <summary>The camera that follows the player.</summary>
    public CameraView Camera(EntityKey player, int width, int height, int scale)
    {
        WorldPosition focus = _replica.TryGet(player, out ReplicaEntity? self) ? Placement(self) : default;

        // Screen pixels per world unit, as a fraction so that any tile size stays exact.
        var numerator = scale * _content.Rules.TileSize;
        return new CameraView(
            Snap(focus.X - (int)((long)width * WorldUnits.PerTile / numerator / 2)),
            Snap(focus.Y - (int)((long)height * WorldUnits.PerTile / numerator / 2)),
            numerator,
            WorldUnits.PerTile,
            width,
            height);
    }

    public void Dispose()
    {
        _textures.Dispose();
        _adapter.Dispose();
        _batch.Dispose();
    }

    /// <summary>Where an entity is drawn this frame, on a whole art pixel so nothing shimmers.</summary>
    public WorldPosition Placement(ReplicaEntity entity) =>
        _shown.TryGetValue(entity.Key, out var at)
            ? new WorldPosition(Snap((int)at.X), Snap((int)at.Y))
            : entity.Position.World;

    // The first world unit of the art pixel a position falls in.
    private int Snap(int units)
    {
        var tile = _content.Rules.TileSize;
        var pixel = Math.Floor((double)units * tile / WorldUnits.PerTile);
        return (int)Math.Ceiling(pixel * WorldUnits.PerTile / tile);
    }
}
