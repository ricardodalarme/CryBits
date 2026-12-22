using CryBits.Rendering.Assets;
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
internal sealed class WorldView : IDisposable
{
    // The world is drawn at twice the art size.
    private const int Zoom = 2;
    private readonly int _zoomNumerator;
    private const int ZoomDenominator = WorldUnits.PerTile;

    private readonly ContentSnapshot _content;
    private readonly ReplicaWorld _replica;
    private readonly SceneBuilder _scenes;
    private readonly SpriteBatch _batch;
    private readonly SpriteBatchAdapter _adapter;
    private readonly TextureCache _textures;
    private readonly MonoGameRenderer _renderer;
    private readonly Dictionary<EntityKey, (double X, double Y)> _shown = [];

    public WorldView(GraphicsDevice device, IAssetImageSource images, ContentSnapshot content, ReplicaWorld replica)
    {
        _content = content;
        _replica = replica;
        _zoomNumerator = Zoom * content.Rules.TileSize;
        _scenes = new SceneBuilder(new MapSceneBuilder(content.Assets, content.Rules.TileSize), content.Assets);
        _batch = new SpriteBatch(device);
        _adapter = new SpriteBatchAdapter(_batch);
        _textures = new TextureCache(images, new MonoGameTextureFactory(device));
        _textures.Activate(content.Revision);
        _renderer = new MonoGameRenderer(_adapter, _textures, new GraphicsState(device), FontAtlasCatalog.Empty);
    }

    /// <summary>Eases every entity toward its last replicated position.</summary>
    public void Update(double seconds)
    {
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
        WorldPosition focus = _replica.TryGet(player, out ReplicaEntity? self) ? Placement(self) : default;
        var origin = new WorldPosition(
            focus.X - (width * ZoomDenominator / _zoomNumerator / 2),
            focus.Y - (height * ZoomDenominator / _zoomNumerator / 2));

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
            Camera = new CameraView(origin.X, origin.Y, _zoomNumerator, ZoomDenominator, width, height),
            Replica = _replica,
            Placement = Placement,
            Overlays = overlays.Build(),
        });
        _renderer.Draw(frame);
    }

    public void Dispose()
    {
        _textures.Dispose();
        _adapter.Dispose();
        _batch.Dispose();
    }

    private WorldPosition Placement(ReplicaEntity entity) =>
        _shown.TryGetValue(entity.Key, out var at)
            ? new WorldPosition((int)at.X, (int)at.Y)
            : entity.Position.World;
}
