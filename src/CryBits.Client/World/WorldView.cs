using CryBits.Rendering.Assets;
using CryBits.Client.Events;
using CryBits.Client.Prediction;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Views;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Interpolation;
using CryBits.Rendering.Map;
using CryBits.Client.MonoGame;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Text;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.World;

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
    private readonly Dictionary<EntityKey, WorldPosition> _shown = [];
    private readonly Dictionary<EntityKey, CharacterAnimationCue> _animationCues = [];
    private readonly ClientEventReader _events;
    private readonly WorldLabels _labels;
    private readonly Func<PredictionQueue?> _prediction;
    private readonly InterpolationClock _clock = new(delayTicks: 1);

    private EntityKey _player;
    private ulong _newestTick;
    private double _tickRemainder;
    private bool _clockStarted;
    private ulong _animationTick;
    private double _animationRemainder;

    public WorldView(
        GraphicsDevice device,
        IAssetImageSource images,
        ContentSnapshot content,
        ReplicaWorld replica,
        ClientEventStream events,
        string fontFolder,
        Func<PredictionQueue?>? prediction = null)
    {
        var (font, page) = LoadFont(device, fontFolder);
        _labels = new WorldLabels(FontPage, font.LineHeight);
        _events = events.Subscribe();
        _prediction = prediction ?? (static () => null);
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

    /// <summary>Interpolates the other characters, advances the prediction, and collects world feedback.</summary>
    public void Update(double seconds, EntityKey player)
    {
        _player = player;
        if (_prediction() is { } predicted)
        {
            predicted.AdvanceVisual((int)Math.Round(seconds * 1000.0));
        }

        // The shared animation clock advances with simulation time, independently of whether any
        // entity moved this frame, so idle, combat and tile animations stay alive while standing.
        _animationRemainder += Math.Max(0.0, seconds) * 30.0;
        if (_animationRemainder >= 1.0)
        {
            var elapsedTicks = (ulong)_animationRemainder;
            _animationRemainder -= elapsedTicks;
            _animationTick += elapsedTicks;
        }

        _labels.Update(seconds);
        while (_events.TryRead(out ClientEvent raised))
        {
            if (raised.Kind == ClientEventKind.ReplicaReset)
            {
                _clockStarted = false;
                _shown.Clear();
                _animationCues.Clear();
            }

            RecordAnimationCue(raised);
            Feedback.Show(_labels, raised, player);
        }

        ulong newest = 0;
        foreach (ReplicaEntity entity in _replica.Entities)
        {
            if (entity.PositionHistory.HasSamples && entity.PositionHistory.NewestTick > newest)
            {
                newest = entity.PositionHistory.NewestTick;
            }
        }

        if (newest != 0)
        {
            // Start on the server timeline, and restart after a keyframe or a large jump. Between them the
            // render clock advances with frame time, so remote characters move between two snapshots.
            if (!_clockStarted || newest < _newestTick || newest - _newestTick > 10)
            {
                _clock.Reset(newest);
                _tickRemainder = 0;
                _clockStarted = true;
            }

            _newestTick = newest;
            _tickRemainder += seconds * 30.0;
            int ticks = (int)_tickRemainder;
            if (ticks > 0)
            {
                _tickRemainder -= ticks;
                _clock.Advance(ticks);
            }
        }

        foreach (ReplicaEntity entity in _replica.Entities)
        {
            if (_clockStarted && entity.PositionHistory.HasSamples)
            {
                _shown[entity.Key] = _clock.Resolve(entity.PositionHistory.Samples).World;
            }
            else
            {
                _shown[entity.Key] = entity.Position.World;
            }
        }
    }

    public void Draw(MapContent map, EntityKey player, int width, int height)
    {
        _player = player;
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
            AnimationTick = _animationTick,
            AnimationCue = CueFor,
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

    private void RecordAnimationCue(in ClientEvent raised)
    {
        switch (raised.Kind)
        {
            case ClientEventKind.Damage:
                _animationCues[raised.Subject] = new CharacterAnimationCue(CharacterAnimation.Attack, _animationTick);
                _animationCues[raised.Target] = new CharacterAnimationCue(CharacterAnimation.Hurt, _animationTick);
                break;
            case ClientEventKind.EntityDied:
                _animationCues[raised.Subject] = new CharacterAnimationCue(CharacterAnimation.Death, _animationTick);
                break;
            case ClientEventKind.EntityDespawned:
                _animationCues.Remove(raised.Subject);
                break;
        }
    }

    private CharacterAnimationCue? CueFor(ReplicaEntity entity) =>
        _animationCues.TryGetValue(entity.Key, out CharacterAnimationCue cue) ? cue : null;

    public void Dispose()
    {
        _textures.Dispose();
        _adapter.Dispose();
        _batch.Dispose();
    }

    /// <summary>Where an entity is drawn this frame, on a whole art pixel so nothing shimmers.</summary>
    public WorldPosition Placement(ReplicaEntity entity)
    {
        if (entity.Key == _player && _prediction() is { } predicted)
        {
            WorldPosition predictedAt = predicted.RenderWorldPosition;
            return new WorldPosition(Snap(predictedAt.X), Snap(predictedAt.Y));
        }

        return _shown.TryGetValue(entity.Key, out WorldPosition at)
            ? new WorldPosition(Snap(at.X), Snap(at.Y))
            : entity.Position.World;
    }

    // The first world unit of the art pixel a position falls in.
    private int Snap(int units)
    {
        var tile = _content.Rules.TileSize;
        var pixel = Math.Floor((double)units * tile / WorldUnits.PerTile);
        return (int)Math.Ceiling(pixel * WorldUnits.PerTile / tile);
    }
}
