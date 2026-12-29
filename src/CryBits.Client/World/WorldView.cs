using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Client.MonoGame;
using CryBits.Client.Prediction;
using CryBits.Client.Settings;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Assets;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Effects;
using CryBits.Rendering.Interpolation;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Text;
using CryBits.Rendering.Views;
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
    private readonly MinimapRenderer _minimap;
    private readonly PortraitRenderer _portraits;
    private readonly Dictionary<EntityKey, WorldPosition> _shown = [];
    private readonly List<ReplicaEntity> _areaOrder = [];
    private readonly WorldAnimationCues _animationCues = new();
    private readonly VisualStage _visuals;
    private readonly LastingVisuals _lasting;
    private readonly HitFeel _feel = new();
    private readonly ClientEventReader _events;
    private readonly WorldLabels _labels;
    private readonly Func<PredictionQueue?> _prediction;
    private readonly InterpolationClock _clock = new(delayTicks: 1);

    private EntityKey _player;
    private MapContent? _map;
    private readonly int _fontHeight;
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
        Interface.InterfaceFiles interfaceFiles,
        Func<PredictionQueue?>? prediction = null
    )
    {
        var (font, page) = LoadFont(device, interfaceFiles);
        _labels = new WorldLabels(FontPage, font.LineHeight);
        _fontHeight = font.LineHeight;
        _events = events.Subscribe();
        _prediction = prediction ?? (static () => null);
        images = new WithFontPage(images, page);
        _content = content;
        _replica = replica;
        _sky = new SkyState { Gate = _flashes };
        _visuals = new VisualStage { Gate = _flashes };
        _lasting = new LastingVisuals(content, _visuals);
        _scenes = new SceneBuilder(
            new MapSceneBuilder(content.Assets, content.Rules.TileSize),
            content.Assets,
            content.Definitions
        );
        _batch = new SpriteBatch(device);
        _adapter = new SpriteBatchAdapter(_batch);
        _textures = new TextureCache(images, new MonoGameTextureFactory(device));
        _textures.Activate(content.Revision);
        _renderer = new MonoGameRenderer(_adapter, _textures, new GraphicsState(device), new FontAtlasCatalog([font]));
        _minimap = new MinimapRenderer(device, _scenes, _renderer, _batch);
        _portraits = new PortraitRenderer(
            device,
            _renderer,
            content,
            new MapSceneBuilder(content.Assets, content.Rules.TileSize).ToWorldUnits(1)
        );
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
        _animationRemainder += Math.Max(0.0, seconds) * TickRate;
        if (_animationRemainder >= 1.0)
        {
            var elapsedTicks = (ulong)_animationRemainder;
            _animationRemainder -= elapsedTicks;
            _animationTick += elapsedTicks;
            HoldStopped(elapsedTicks);
        }

        _feel.Advance(seconds);
        FollowScene(seconds);

        _labels.Update(seconds);
        while (_events.TryRead(out var raised))
        {
            if (raised is ReplicaResetRaised)
            {
                _clockStarted = false;
                _shown.Clear();
                _visuals.Clear();
                _lasting.Clear();
                _feel.Clear();
                _landing.Clear();
                _pictures.Clear();
            }

            if (raised is EntityDespawnedRaised)
            {
                _pictures.Remove(raised.Subject);
            }

            if (Delayed(raised))
            {
                continue;
            }

            _animationCues.Record(raised, _animationTick);
            StartVisual(raised);
            Feedback.Show(_labels, raised, player, Words, HideSmallNumbers && IsSmallHit(raised));
        }

        Land(seconds, player);

        ulong newest = 0;
        foreach (var entity in _replica.Entities)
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
            _tickRemainder += seconds * TickRate;
            var ticks = (int)_tickRemainder;
            if (ticks > 0)
            {
                _tickRemainder -= ticks;
                _clock.Advance(ticks);
            }
        }

        foreach (var entity in _replica.Entities)
        {
            _animationCues.Observe(entity.Key, entity.Vitals is { MaxHp: > 0, Hp: <= 0 });
            _animationCues.Follow(
                entity.Key,
                entity.Movement is { Moving: true },
                entity.Emote,
                _animationTick,
                _replica.LastServerTick
            );
            if (_clockStarted && entity.PositionHistory.HasSamples)
            {
                _shown[entity.Key] = _clock.Resolve(entity.PositionHistory.Samples).World;
            }
            else
            {
                _shown[entity.Key] = entity.Position.World;
            }
        }

        foreach (var entity in _replica.Entities)
        {
            ObserveMarks(entity);
        }

        _visuals.Advance(seconds, Anchors);
        _lasting.TickRate = TickRate;
        _lasting.Update(_replica.Entities, seconds, Anchors);
        foreach (var begun in _lasting.Begun)
        {
            AddEffectSound(begun.Effect, begun.Owner, begun.At);
        }

        _lasting.Begun.Clear();
    }

    public void Draw(MapContent map, EntityKey player, int width, int height)
    {
        _player = player;
        _map = map;
        _visuals.Viewer = player;
        var scale = Display.WorldScale(width, height, _content.Rules.TileSize);
        var camera = SceneShake(Shaken(Camera(player, width, height, scale)));

        var overlays = new DrawListBuilder();
        foreach (var entity in _replica.Entities)
        {
            // Ground items carry no appearance; they show their item's icon.
            if (
                entity.GroundItem is { } ground
                && !entity.Appearance.HasSprite
                && _content.Definitions.Items.TryGet(ground.Item, out var item)
            )
            {
                var at = Placement(entity);
                var lightRadius = RarityFeedback.GroundLightRadius(_content.Definitions, item);
                if (lightRadius > 0 && RarityFeedback.GroundLightColor(_content.Definitions, item) is { } light)
                {
                    overlays.Add(
                        new DrawQuad(
                            new RectF(at.X - lightRadius, at.Y - lightRadius, lightRadius * 2, lightRadius * 2),
                            light,
                            entity.Position.Floor != 0 ? SceneLayers.RaisedCharacters : SceneLayers.GroundEntities,
                            at.Y - 1
                        )
                    );
                }

                overlays.Add(
                    new DrawSprite(
                        item.Icon,
                        new RectF(at.X - 384, at.Y - 384, 768, 768),
                        null,
                        entity.Position.Floor != 0 ? SceneLayers.RaisedCharacters : SceneLayers.GroundEntities,
                        at.Y,
                        Rgba.White,
                        SpriteFlip.None
                    )
                );
            }
        }

        AddGroundAreas(overlays);
        AddModuleVisuals(overlays);
        AddTargetMark(overlays);
        AddEvents(overlays, map);
        AddProjectiles(overlays);
        var seen = camera.VisibleWorld;
        _visuals.Draw(overlays, ArtPixel, _content.Assets, new RectF(seen.X, seen.Y, seen.Width, seen.Height));
        AddAtmosphere(overlays, map, camera);
        AddEffectFlash(overlays, camera);
        var frame = _scenes.Build(
            new SceneBuildRequest
            {
                Map = map,
                Revision = _content.Revision,
                Camera = camera,
                Replica = _replica,
                AnimationTick = _animationTick,
                AnimationCue = CueFor,
                Placement = Pushed,
                Floor = FloorOf,
                Flash = entity => _feel.FlashOf(entity.Key),
                Overlays = overlays.Build(),
                Puppets = _puppets,
                Hidden = HiddenByScene,
            }
        );
        _renderer.Draw(frame);
        if (Scene is { } scene)
        {
            DrawScene(scene, width, height);
        }
        else
        {
            DrawLabels(camera, player, width, height);
        }
    }

    private void AddGroundAreas(DrawListBuilder overlays)
    {
        _areaOrder.Clear();
        foreach (var entity in _replica.Entities)
        {
            if (entity.Area is not null)
            {
                _areaOrder.Add(entity);
            }
        }

        _areaOrder.Sort(static (left, right) => left.Key.Value.CompareTo(right.Key.Value));
        var now = _replica.LastServerTick > long.MaxValue ? long.MaxValue : (long)_replica.LastServerTick;
        var friends = _replica.TryGet(_player, out var self) ? self.FriendlyAreas : AreaFriends.Empty;
        foreach (var entity in _areaOrder)
        {
            if (entity.Area is not { } area)
            {
                continue;
            }

            var anchor = new Position(default, Placement(entity), entity.Position.Facing, entity.Position.Floor);
            var friendly = GroundAreaOverlay.IsFriendly(friends, entity.Key);
            GroundAreaOverlay.Draw(overlays, anchor, area, friendly, now);
        }
    }

    /// <summary>The visuals the game's modules draw over entities.</summary>
    public ClientModuleBridge? Modules { get; set; }

    private void AddModuleVisuals(DrawListBuilder overlays)
    {
        if (Modules is null)
        {
            return;
        }

        foreach (var entity in _replica.Entities)
        {
            Modules.DrawEntityVisuals(
                new EntityComponents(entity),
                new EntityVisualContext(entity.Key, entity.Kind, Placement(entity), entity.Position.Facing, overlays)
            );
        }
    }

    private sealed class EntityComponents(ReplicaEntity entity) : IComponentSource
    {
        public bool TryGet<T>(out T component)
            where T : unmanaged => entity.TryGet(out component);
    }

    /// <summary>The camera that follows the player and stays over the map it last drew.</summary>
    public CameraView Camera(EntityKey player, int width, int height, int scale)
    {
        var focus = _replica.TryGet(player, out var self) ? Placement(self) : default;
        if (Scene is { } scene)
        {
            focus = SceneFocus(scene, focus);
        }

        // Screen pixels per world unit, as a fraction so that any tile size stays exact.
        // A scene may bring the picture closer or farther, in percent.
        var zoom = Scene is { } playing
            ? (int)Math.Round(Rendering.Cutscenes.CutsceneStage.Zoom(playing, _sceneTicks))
            : 100;
        var numerator = scale * _content.Rules.TileSize * zoom;
        var denominator = WorldUnits.PerTile * 100;
        return OverMap(
            new CameraView(
                Snap(focus.X - (int)((long)width * denominator / numerator / 2)),
                Snap(focus.Y - (int)((long)height * denominator / numerator / 2)),
                numerator,
                denominator,
                width,
                height
            )
        );
    }

    // The one place the camera is held to the map: following, cutscenes, shakes and clicks all pass here.
    private CameraView OverMap(CameraView camera, WorldPosition shake = default) =>
        _map is { } map
            ? camera.KeptInside(WorldBounds.FromTiles(map.Definition.Bounds), ArtPixel, shake)
            : camera.WithOrigin(new WorldPosition(camera.OriginX + shake.X, camera.OriginY + shake.Y));

    private CharacterAnimationCue? CueFor(ReplicaEntity entity) =>
        _puppetCues.TryGetValue(entity.Key, out var acting) ? acting : _animationCues.CueFor(entity);

    /// <summary>Renders the corner minimap texture when visible, or returns <see langword="null"/>.</summary>
    public Texture2D? Picture(Interface.Portrait portrait) => _portraits.Picture(portrait);

    public Texture2D? RenderMinimap(MapContent map, EntityKey player, Maps.MinimapWindow window, int interfaceScale)
    {
        if (!window.IsVisibleOnHud || !_replica.TryGet(player, out var self))
        {
            return null;
        }

        _player = player;
        var focus = Placement(self);
        var facing =
            _prediction() is { } predicted && predicted.Position.Facing != Direction.None
                ? predicted.Position.Facing
                : self.Position.Facing;
        return _minimap.Render(
            map,
            _content.Revision,
            focus,
            facing,
            window.Zoom,
            window.IsRound,
            interfaceScale,
            window.Marks.Collect(QuestMark),
            window.Marks
        );
    }

    /// <summary>Renders the map window's picture when it is open, or returns <see langword="null"/>.</summary>
    public Texture2D? RenderWholeMap(MapContent map, EntityKey player, Maps.MapWindow window, int interfaceScale)
    {
        if (window.PictureSize(interfaceScale) is not { } size || !_replica.TryGet(player, out var self))
        {
            return null;
        }

        _player = player;
        window.QuestMark = QuestMark;
        return _minimap.RenderWhole(
            map,
            _content.Revision,
            Placement(self),
            self.Position.Facing,
            size.Width,
            size.Height,
            interfaceScale,
            window.Marks.Collect(QuestMark),
            window.Chosen,
            window.Marks
        );
    }

    public void Dispose()
    {
        _minimap.Dispose();
        _portraits.Dispose();
        _textures.Dispose();
        _adapter.Dispose();
        _batch.Dispose();
    }

    // The player is drawn where the prediction has them, so also on the floor it has them on.
    private int FloorOf(ReplicaEntity entity) =>
        entity.Key == _player && _prediction() is { } predicted ? predicted.Position.Floor : entity.Position.Floor;

    /// <summary>Where an entity is drawn this frame, on a whole art pixel so nothing shimmers.</summary>
    public WorldPosition Placement(ReplicaEntity entity)
    {
        if (entity.Key == _player && _prediction() is { } predicted)
        {
            var predictedAt = predicted.RenderWorldPosition;
            return new WorldPosition(Snap(predictedAt.X), Snap(predictedAt.Y));
        }

        return _shown.TryGetValue(entity.Key, out var at)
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

    /// <summary>Whether ordinary hits under a twentieth of the target's health show no number.</summary>
    public bool HideSmallNumbers { get; set; }

    /// <summary>The quest mark an NPC shows the local player, or empty.</summary>
    public Func<ContentId<NpcDefinition>, string>? QuestMark { get; set; }

    /// <summary>Looks up the localized words floating over characters; unset uses English.</summary>
    public Func<string, string, string>? Words { get; set; }

    private bool IsSmallHit(in ClientEvent raised) =>
        raised is DamageRaised damage
        && _replica.TryGet(damage.Target, out var target)
        && (long)damage.DamageAmount * 20 < target.Vitals.MaxHp;
}
