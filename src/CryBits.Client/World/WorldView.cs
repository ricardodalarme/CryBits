using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Client.Combat;
using CryBits.Client.Events;
using CryBits.Client.Inventory;
using CryBits.Client.Modules;
using CryBits.Client.MonoGame;
using CryBits.Client.Prediction;
using CryBits.Client.Progression;
using CryBits.Client.Settings;
using CryBits.Client.Spells;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Assets;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Camera;
using CryBits.Rendering.Cutscenes;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Effects;
using CryBits.Rendering.Interpolation;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Text;
using CryBits.Rendering.Views;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.World;

// The air of the map: darkness, lights, weather and fog.

/// <summary>A sound a mark asks for.</summary>
/// <param name="Sound">The sound, or empty for the step sound of the map.</param>
/// <param name="Subject">Who makes it.</param>
/// <param name="At">Where.</param>
/// <param name="Wait">The seconds until it is due.</param>
internal readonly record struct MarkSound(AssetId Sound, EntityKey Subject, WorldPosition At, float Wait = 0);

// What a maker marked on the steps of an animation: sounds, effects and when the blow lands.

// The projectiles the replicated casters have in flight.

// The visual effects on the map.

/// <summary>Draws the map and the replicated entities with a camera that follows the player.</summary>
internal sealed class WorldView : IDisposable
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

    // Players carry a small light, so nobody is lost in a black cave.
    private const int PlayerLightRadius = 5 * WorldUnits.PerTile / 2;
    private const int SceneLightRadius = 4 * WorldUnits.PerTile;

    private readonly LightField _lightField = new();
    private readonly List<LightSource> _lights = [];
    private MapContent? _litMap;
    private ImmutableArray<LightSource> _tileLights = [];

    // Lightning and effects share one limit on flashing.
    private readonly FlashGate _flashes = new();
    private readonly SkyState _sky;
    private bool _underRoof;

    /// <summary>Whether lightning is a soft glow that does not flicker.</summary>
    public bool ReduceFlashing
    {
        get => _visuals.ReduceFlashing;
        set => _visuals.ReduceFlashing = _feel.ReduceFlashing = value;
    }

    /// <summary>World ticks that had passed when the server's ticks started.</summary>
    public ulong ClockOffset { get; set; }

    /// <summary>The server's ticks per second.</summary>
    public int TickRate { get; set; } = Core.Time.TickRate.DefaultHertz;

    /// <summary>The minute of the game day, or <see langword="null"/> for a game without a clock.</summary>
    public int? MinuteOfDay =>
        _content.Rules.Clock.Runs ? _content.Rules.Clock.MinuteOfDay((ulong)(_sky.Seconds * TickRate), TickRate) : null;

    /// <summary>Whether weather draws fewer particles.</summary>
    public bool LessWeather { get; set; }

    /// <summary>The weather around the player, or <see langword="null"/> under a roof or a clear sky.</summary>
    public WeatherDefinition? Weather => _underRoof || _sky.Amount <= 0 ? null : _sky.Weather;

    /// <summary>How much of <see cref="Weather"/> is there, from 0 to 1.</summary>
    public float WeatherAmount => Weather is null ? 0 : _sky.Amount;

    /// <summary>Whether lightning struck since the last call, so thunder can follow.</summary>
    public bool TakeThunder() => _sky.TakeStrike() && Weather is not null;

    /// <summary>Moves the sky on: the time, which weather falls, and how much of it.</summary>
    /// <param name="seconds">Real seconds since the last frame.</param>
    /// <param name="map">The map the player is on.</param>
    /// <param name="serverTick">The tick of the newest snapshot, moving or not.</param>
    public void UpdateSky(double seconds, MapContent map, ulong serverTick)
    {
        // The sky follows the server, so two players see the same moment.
        _sky.Advance(seconds, serverTick + ClockOffset, TickRate);
        var environment = map.Definition.Environment;
        var wanted =
            WeatherForecast.Falls(map.Definition.Id, environment, (ulong)(_sky.Seconds * TickRate))
            && environment.Weather is { } id
            && _content.Definitions.Weathers.TryGet(id, out var found)
                ? found
                : null;
        _underRoof = environment.Indoors || UnderRoof(map);
        _sky.Turn(seconds, map, wanted);
    }

    private bool UnderRoof(MapContent map)
    {
        if (!_replica.TryGet(_player, out var self))
        {
            return false;
        }

        var at = Placement(self);
        foreach (var area in map.Definition.Areas)
        {
            if (
                area.Kind == MapAreaKind.Indoors
                && at.X >= area.Rect.X
                && at.X < area.Rect.X + area.Rect.Width
                && at.Y >= area.Rect.Y
                && at.Y < area.Rect.Y + area.Rect.Height
            )
            {
                return true;
            }
        }

        return false;
    }

    private void AddAtmosphere(DrawListBuilder overlays, MapContent map, CameraView camera)
    {
        var environment = map.Definition.Environment;
        var view = camera.VisibleWorld;
        var pixel = Math.Max(1, WorldUnits.PerTile / _content.Rules.TileSize);
        var weather = Weather;
        var amount = WeatherAmount;

        if (!_underRoof)
        {
            if (environment.FogTexture is { } fog)
            {
                AddFog(overlays, view, pixel, fog, environment.FogOpacity / 100f);
            }

            if (weather?.FogPicture is { } mist)
            {
                AddFog(overlays, view, pixel, mist, amount * weather.FogOpacity / 100f);
            }
        }

        var flash = 0f;
        if (weather is not null)
        {
            WeatherField.AddParticles(overlays, view, pixel, weather, _sky.Seconds, LessWeather ? amount / 3 : amount);
            flash = _sky.Flash;
        }

        // A roof keeps out the night as well as the rain. Weather dims what is left lit, and lightning
        // opens the dark for a moment.
        var night = !_underRoof && MinuteOfDay is { } minute ? _content.Rules.Clock.Darkness(minute) : 0;
        var clear =
            (1f - (Math.Max(environment.Darkness, night) / 100f)) * (1f - ((weather?.Darkness ?? 0) * amount / 100f));
        var darkness = (int)Math.Round((1f - clear) * 100f * (1f - (ReduceFlashing ? 0 : flash * 0.8f)));
        AddDarkness(overlays, map, view, darkness);

        if (flash > 0)
        {
            var alpha = (byte)((ReduceFlashing ? 0.08f : 0.45f * flash) * 255f);
            overlays.Add(
                new DrawQuad(
                    new RectF(view.X, view.Y, view.Width, view.Height),
                    new Rgba(225, 232, 255, alpha),
                    SceneLayers.Flash,
                    0
                )
            );
        }
    }

    private void AddFog(DrawListBuilder overlays, WorldBounds view, int pixel, AssetId picture, float opacity)
    {
        if (_content.Assets.TryGet(picture, out var descriptor))
        {
            WeatherField.AddFog(
                overlays,
                view,
                pixel,
                picture,
                descriptor.Width,
                descriptor.Height,
                opacity,
                _sky.Seconds
            );
        }
    }

    private void AddDarkness(DrawListBuilder overlays, MapContent map, WorldBounds view, int darkness)
    {
        if (darkness <= 0)
        {
            return;
        }

        if (!ReferenceEquals(map, _litMap))
        {
            _litMap = map;
            _tileLights = LightSource.FromTiles(map);
        }

        _lights.Clear();
        _lights.AddRange(_tileLights);
        foreach (var entity in _replica.Entities)
        {
            if (entity.Kind == EntityKind.Player)
            {
                var at = Placement(entity);
                _lights.Add(new LightSource(at.X, at.Y, PlayerLightRadius, LightSource.Warm, Flickers: false));
            }
        }

        // A scene looks away from the player, so the light goes with what it looks at.
        if (Scene is { } scene && _replica.TryGet(_player, out var self))
        {
            var focus = SceneFocus(scene, Placement(self));
            _lights.Add(new LightSource(focus.X, focus.Y, SceneLightRadius, LightSource.Warm, Flickers: false));
        }

        _visuals.AddLights(_lights);
        _lightField.Add(overlays, view, WorldUnits.PerTile / 4, LightField.Darkness(darkness), _lights, _animationTick);
    }

    private const double SceneRate = CutsceneStage.TicksPerSecond;

    private CutsceneWatch _watch;
    private double _sceneTicks;
    private double _heardTo;
    private readonly List<ReplicaEntity> _puppets = [];
    private readonly Dictionary<EntityKey, CharacterAnimationCue> _puppetCues = [];
    private readonly Dictionary<string, EntityKey> _puppetKeys = [];
    private readonly HashSet<ContentId<NpcDefinition>> _replaced = [];
    private bool _selfReplaced;

    /// <summary>The scene being watched, or <see langword="null"/>.</summary>
    public CutsceneDefinition? Scene { get; private set; }

    /// <summary>The line someone says in the scene now.</summary>
    public DialogueStep? SceneLine { get; private set; }

    /// <summary>The sounds the scene plays, until they are taken.</summary>
    public List<AssetId> SceneSounds { get; } = [];

    /// <summary>The music the scene put in place of the map's, or <see langword="null"/>.</summary>
    public AssetId? SceneMusic { get; private set; }

    // The player's own clock runs it, from the moment the server's word arrives until the server takes it back.
    private void FollowScene(double seconds)
    {
        var watch = _replica.TryGet(_player, out var self) && self.TryGet(out CutsceneWatch read) ? read : default;

        // Votes and health change while it plays; only another showing starts the clock again.
        if (watch.Cutscene != _watch.Cutscene || watch.Started != _watch.Started)
        {
            _watch = watch;
            _sceneTicks = 0;
            _heardTo = -1;
            SceneMusic = null;
            SceneSounds.Clear();
        }
        else
        {
            _sceneTicks += seconds * SceneRate;
        }

        Scene =
            watch.IsWatching && _content.Definitions.Get<CutsceneDefinition>().TryGet(watch.Cutscene, out var scene)
                ? scene
                : null;

        _puppets.Clear();
        _puppetCues.Clear();
        _replaced.Clear();
        _selfReplaced = false;
        SceneLine = null;
        if (Scene is null)
        {
            SceneMusic = null;
            return;
        }

        SceneLine = CutsceneStage.Line(Scene, _sceneTicks);
        foreach (var step in CutsceneStage.Heard(Scene, _heardTo, _sceneTicks))
        {
            if (step is SoundStep sound)
            {
                SceneSounds.Add(sound.Sound);
            }
            else if (step is MusicStep music)
            {
                SceneMusic = music.Music;
            }
        }

        _heardTo = _sceneTicks;
        foreach (var actor in CutsceneStage.Actors(Scene, _sceneTicks))
        {
            Stage(actor, watch.Map);
        }
    }

    private void Stage(in ActorPose actor, MapId map)
    {
        if (!_puppetKeys.TryGetValue(actor.Name, out var key))
        {
            key = new EntityKey(Guid.NewGuid());
            _puppetKeys[actor.Name] = key;
        }

        if (actor.Npc.IsEmpty)
        {
            if (!_replica.TryGet(_player, out var self) || !self.TryGet(out Appearance worn))
            {
                return;
            }

            _selfReplaced = true;
            self.TryGet(out PlayerProfile profile);
            self.TryGet(out EquipmentState equipment);
            var components = ReplicaComponentSet.Of(
                new Position(map, actor.At, actor.Facing),
                new MovementState(0, MovementMode.Walk, 0, actor.Walking),
                worn,
                profile,
                equipment
            );
            _puppets.Add(ReplicaEntity.Puppet(key, EntityKind.Player, components, actor.Walked));
        }
        else
        {
            if (!_content.Definitions.Npcs.TryGet(actor.Npc, out var npc))
            {
                return;
            }

            if (actor.Replaces)
            {
                _replaced.Add(actor.Npc);
            }

            _puppets.Add(ReplicaEntity.NpcPuppet(key, npc, map, actor.At, actor.Facing, actor.Walking, actor.Walked));
        }

        if (CutsceneStage.Cue(actor, _animationTick, TickRate) is { } cue)
        {
            _puppetCues[key] = cue;
        }
    }

    private bool HiddenByScene(ReplicaEntity entity) =>
        (_selfReplaced && entity.Key == _player) || (entity.Npc is { } kind && _replaced.Contains(kind));

    private WorldPosition SceneFocus(CutsceneDefinition scene, WorldPosition player) =>
        CutsceneStage.Camera(scene, _sceneTicks, player, step => Nearest(step.Npc, player));

    private WorldPosition? Nearest(ContentId<NpcDefinition> npc, WorldPosition from) =>
        _replica
            .Entities.Where(entity =>
                entity.Npc is { } kind && kind == npc && entity.Vitals is not { MaxHp: > 0, Hp: <= 0 }
            )
            .OrderBy(entity => entity.Position.World.DistanceSquared(from))
            .Select(entity => (WorldPosition?)Placement(entity))
            .FirstOrDefault();

    private CameraView SceneShake(CameraView camera)
    {
        if (Scene is not { } scene || !_visuals.Shakes)
        {
            return camera;
        }

        var (x, y) = CutsceneStage.Shake(scene, _sceneTicks);
        return x == 0 && y == 0 ? camera : OverMap(camera, new WorldPosition(x * ArtPixel, y * ArtPixel));
    }

    private void DrawScene(CutsceneDefinition scene, int width, int height)
    {
        var curtains = new DrawListBuilder();
        CutsceneStage.AddCurtains(
            curtains,
            scene,
            _sceneTicks,
            width,
            height,
            id => _content.Assets.TryGet(id, out var image) ? (image.Width, image.Height) : null,
            Display.WorldScale(width, height, _content.Rules.TileSize)
        );
        _renderer.Draw(curtains.Build(), new CameraView(0, 0, 1, 1, width, height));

        var scale = Display.InterfaceScale(width, height) * 2;
        var titles = new DrawListBuilder();
        CutsceneStage.AddTitles(
            titles,
            scene,
            _sceneTicks,
            width / scale,
            height / scale,
            FontPage,
            _fontHeight,
            SceneWords
        );
        _renderer.Draw(titles.Build(), new CameraView(0, 0, scale, 1, width, height));
    }

    /// <summary>A text of a scene, with the watcher's name put in.</summary>
    public string SceneWords(CryBits.Content.Localization.LocalizationKey key)
    {
        var name = _replica.TryGet(_player, out var self) && self.Profile is { } profile ? profile.Name : string.Empty;
        return Localized(key).Replace("{name}", name, StringComparison.Ordinal);
    }

    // The pictures of the event pages the player sees, one on each tile an event covers.
    private void AddEvents(DrawListBuilder overlays, MapContent map)
    {
        if (!_replica.TryGet(_player, out var self) || self.Events.Map != map.Definition.Id)
        {
            return;
        }

        var events = map.Definition.Events;
        foreach (var seen in self.Events.Seen)
        {
            if (
                seen.Placement >= events.Length
                || !_content.Definitions.Events.TryGet(events[seen.Placement].Event, out var definition)
                || seen.Page >= definition.Pages.Length
                || definition.Pages[seen.Page] is not { Picture.IsEmpty: false } page
            )
            {
                continue;
            }

            var placement = events[seen.Placement];
            var layer = page.Layer switch
            {
                EventLayer.Below => SceneLayers.GroundEntities,
                EventLayer.Above => SceneLayers.Fringe,
                _ => SceneLayers.Characters,
            };
            for (var y = 0; y < placement.Height; y++)
            {
                for (var x = 0; x < placement.Width; x++)
                {
                    var left = (placement.Position.X + x) * WorldUnits.PerTile;
                    var top = (placement.Position.Y + y) * WorldUnits.PerTile;
                    overlays.Add(
                        new DrawSprite(
                            page.Picture,
                            new RectF(left, top, WorldUnits.PerTile, WorldUnits.PerTile),
                            null,
                            layer,
                            top + (WorldUnits.PerTile / 2),
                            Rgba.White,
                            SpriteFlip.None
                        )
                    );
                }
            }
        }
    }

    private static readonly AssetId FontPage = new(new Guid("6b1f4d52-0f0e-4f55-9a57-3c7f8a5b2d10"));

    private static (FontAtlas Font, AssetImage Page) LoadFont(GraphicsDevice device, Interface.InterfaceFiles files)
    {
        var file = files
            .Paths()
            .FirstOrDefault(static path =>
                path.StartsWith("FontCache/", StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(path).StartsWith("Font14", StringComparison.OrdinalIgnoreCase)
                && path.EndsWith("_Bold.fnt", StringComparison.OrdinalIgnoreCase)
            )
            ?? throw new InvalidDataException("The interface needs a bold 14 point font in its FontCache folder.");
        if (!files.TryRead(file, out var fnt))
        {
            throw new InvalidDataException($"The interface font '{file}' could not be read.");
        }

        var (atlas, page) = BitmapFont.Parse(System.Text.Encoding.UTF8.GetString(fnt), FontPage);
        var pagePath = "FontCache/" + page;
        if (!files.TryRead(pagePath, out var png))
        {
            throw new InvalidDataException($"The interface font page '{pagePath}' is missing.");
        }

        using var stream = new MemoryStream(png, writable: false);
        using var texture = Texture2D.FromStream(device, stream);
        var pixels = new byte[texture.Width * texture.Height * 4];
        texture.GetData(pixels);
        return (atlas, new AssetImage(texture.Width, texture.Height, AssetImageFormat.Rgba8888, pixels));
    }

    private void DrawLabels(CameraView camera, EntityKey player, int width, int height)
    {
        var ui = Display.InterfaceScale(width, height);
        var subjects = new List<LabelSubject>();
        foreach (var entity in _replica.Entities)
        {
            var at = Placement(entity);
            var screen = camera.WorldToScreenPixel(at);

            // Sprites hang from their pivot; items without one are centred icons.
            var above =
                entity.Appearance.HasSprite && _content.Assets.TryGet(entity.Appearance.Sprite, out var sprite)
                    ? sprite.PivotY
                    : 12;
            var top = (screen.Y - camera.PixelsFor(above * WorldUnits.PerTile / _content.Rules.TileSize)) / ui;
            // The camera stops at the map's edge, so a character in the top row keeps its name on screen.
            if (screen.Y >= 0)
            {
                top = Math.Max(top, _fontHeight * 2);
            }

            if (Describe(entity, player, screen.X / ui, top) is { } subject)
            {
                subjects.Add(subject);
            }
        }

        // The overlay works in interface units, so its text is as large as the interface's.
        _renderer.Draw(_labels.Build(subjects), new CameraView(0, 0, ui, 1, width, height));
    }

    private LabelSubject? Describe(ReplicaEntity entity, EntityKey player, int x, int top)
    {
        var dead = entity.Vitals.MaxHp > 0 && entity.Vitals.Hp <= 0;
        double? health = entity.Vitals.MaxHp > 0 ? (double)entity.Vitals.Hp / entity.Vitals.MaxHp : null;
        if (entity.Profile is { } profile)
        {
            var color = entity.Key == player ? new Rgba(160, 255, 160, 255) : new Rgba(255, 255, 255, 255);
            var style = entity.NameStyle;
            if (style.Color != 0)
            {
                color = new Rgba((byte)(style.Color >> 16), (byte)(style.Color >> 8), (byte)style.Color, 255);
            }
            else if (profile.Color != 0)
            {
                color = new Rgba((byte)(profile.Color >> 16), (byte)(profile.Color >> 8), (byte)profile.Color, 255);
            }

            return new LabelSubject(
                entity.Key,
                x,
                top,
                profile.DisplayName,
                color,
                health < 1 && !dead ? health : null,
                style.Title.Length > 0
                    ? Shortened(Localized(new CryBits.Content.Localization.LocalizationKey(style.Title)))
                    : string.Empty
            );
        }

        if (entity.Npc is { } npc && _content.Definitions.Npcs.TryGet(npc, out var definition))
        {
            if (dead)
            {
                return null;
            }

            var friendly = definition.Unattackable || definition.Behavior != NpcBehavior.Aggressive;
            return new LabelSubject(
                entity.Key,
                x,
                top,
                Localized(definition.Name),
                friendly ? new Rgba(255, 225, 120, 255) : new Rgba(255, 140, 130, 255),
                friendly && health >= 1 ? null : health,
                definition.Title is { } title ? Localized(title) : string.Empty,
                QuestMark?.Invoke(npc) ?? string.Empty
            );
        }

        return entity.GroundItem is { } ground && _content.Definitions.Items.TryGet(ground.Item, out var item)
            ? new LabelSubject(entity.Key, x, top, Localized(item.Name), new Rgba(215, 215, 215, 255), null)
            : null;
    }

    // A title longer than the check allows must not cover the screen.
    private static string Shortened(string title) =>
        title.Length <= TitleCommand.MaxLength
            ? title
            : string.Concat(title.AsSpan(0, TitleCommand.MaxLength - 3), "...");

    private string Localized(CryBits.Content.Localization.LocalizationKey key) =>
        _content.Localization.TryGet(key, out var text) ? text : key.Value;

    private sealed class WithFontPage(IAssetImageSource inner, AssetImage page) : IAssetImageSource
    {
        public bool TryGet(AssetId id, [NotNullWhen(true)] out AssetImage? image)
        {
            if (id == FontPage)
            {
                image = page;
                return true;
            }

            return inner.TryGet(id, out image);
        }
    }

    // The step each character showed last, to see which marked steps it has just reached.
    private readonly Dictionary<EntityKey, (string Clip, ulong Since, int Picture)> _pictures = [];
    private readonly List<(double Wait, ClientEvent Raised)> _landing = [];

    /// <summary>The sounds of the marks reached since the last read; the game plays and clears them.</summary>
    public List<MarkSound> MarkSounds { get; } = [];

    /// <summary>Whether the character's walk plays its own step sounds.</summary>
    public bool HasOwnSteps(EntityKey key) =>
        _replica.TryGet(key, out var entity)
        && BodyOf(entity) is { SpriteSheet: { } sheet }
        && sheet.TryGetAnimation(CharacterAnimationNames.Walk, out var walk)
        && walk!.Marks.Any(static mark => mark.Kind == AnimationMarkKind.Sound);

    /// <summary>The seconds from an attacker starting to strike until the blow lands.</summary>
    public double HitDelaySeconds(EntityKey attacker) =>
        _replica.TryGet(attacker, out var entity) && BodyOf(entity) is { SpriteSheet: { } sheet } body
            ? AnimationMarks.HitDelayTicks(body, CharacterAnimationPlayer.DirectionIndex(sheet.Directions, entity))
                / (double)TickRate
            : 0;

    /// <summary>The seconds a damage or what it shows waits: only a blow that reaches its target has a marked step.</summary>
    public double HitDelaySeconds(in ClientEvent raised) =>
        raised switch
        {
            DamageRaised { Source: DamageSource.Swing } damage when damage.Outcome != HitOutcome.Heal =>
                HitDelaySeconds(damage.Subject),
            VisualCueRaised { OnBlow: true } cue => HitDelaySeconds(cue.Target),
            _ => 0,
        };

    private AssetDescriptor? BodyOf(ReplicaEntity entity) =>
        _content.Assets.TryGet(CharacterLookResolver.BodySheet(entity, _content.Definitions), out var asset)
            ? asset
            : null;

    private void ObserveMarks(ReplicaEntity entity)
    {
        if (
            BodyOf(entity) is not { } body
            || CharacterAnimationSelector.Playing(entity, body, CueFor(entity), _animationTick) is not { } playing
            || playing.Clip.Marks.IsEmpty
        )
        {
            _pictures.Remove(entity.Key);
            return;
        }

        var shown = Placement(entity);
        var picture = CharacterAnimationPlayer.Picture(entity, body, playing, shown, ArtPixel);
        // An animation on the clock started when it says; walking and standing are one long run.
        var since = playing.Walking || playing.Clip.Loop ? 0 : _animationTick - playing.Elapsed;
        var before =
            _pictures.TryGetValue(entity.Key, out var last) && last.Clip == playing.Clip.Name && last.Since == since
                ? last.Picture
                : -1;
        _pictures[entity.Key] = (playing.Clip.Name, since, picture);
        if (before == picture)
        {
            return;
        }

        foreach (var mark in playing.Clip.Marks)
        {
            if (!AnimationMarks.Reached(mark.Step, before, picture))
            {
                continue;
            }

            if (mark.Kind == AnimationMarkKind.Sound)
            {
                MarkSounds.Add(new MarkSound(new AssetId(mark.Reference), entity.Key, shown));
            }
            else if (
                mark.Kind == AnimationMarkKind.Effect
                && _content.Definitions.VisualEffects.TryGet(
                    new ContentId<VisualEffectDefinition>(mark.Reference),
                    out var effect
                )
                && Anchors(entity.Key) is { } at
            )
            {
                _visuals.Start(effect, VisualStage.SeedFor(shown, _animationTick), entity.Key, at);
                if (effect.Sound is { } sound)
                {
                    MarkSounds.Add(new MarkSound(sound, entity.Key, shown));
                }
            }
        }
    }

    // A stopped character keeps its pose, and its marked steps do not count twice.
    private void HoldStopped(ulong ticks)
    {
        foreach (var key in _feel.Stopped)
        {
            _animationCues.Hold(key, ticks);
            if (_pictures.TryGetValue(key, out var shown) && shown.Since != 0)
            {
                _pictures[key] = (shown.Clip, shown.Since + ticks, shown.Picture);
            }
        }
    }

    // The attacker starts at once; the number and the flinch wait for the marked step.
    private bool Delayed(in ClientEvent raised)
    {
        if (HitDelaySeconds(raised) is not (> 0 and var wait))
        {
            return false;
        }

        if (raised is DamageRaised damage)
        {
            _animationCues.Swing(damage, _animationTick);
        }

        _landing.Add((wait, raised));
        return true;
    }

    private void Land(double seconds, EntityKey player)
    {
        for (var index = 0; index < _landing.Count; index++)
        {
            var (wait, raised) = _landing[index];
            if (wait > seconds)
            {
                _landing[index] = (wait - seconds, raised);
                continue;
            }

            _landing.RemoveAt(index--);
            if (raised is DamageRaised damage)
            {
                _animationCues.Flinch(damage, _animationTick);
            }

            StartVisual(raised);
            Feedback.Show(_labels, raised, player, Words, HideSmallNumbers && IsSmallHit(raised));
        }
    }

    private const int ProjectileSize = 512;
    private const int ShaftWidth = 96;

    private void AddProjectiles(DrawListBuilder overlays)
    {
        foreach (var flying in _lasting.Shots)
        {
            var shot = flying.Shot;
            var weapon = _lasting.Weapon(shot);
            var sprite = _content.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(shot.Source), out var spell)
                ? spell.ProjectileSprite
                : weapon?.ProjectileSprite ?? default;

            // A shot with an effect and no picture is the effect alone.
            if (
                sprite.IsEmpty
                && _lasting.ShotVisual(shot) is { } trail
                && _content.Definitions.VisualEffects.TryGet(trail, out _)
            )
            {
                continue;
            }

            var (x, y) = (flying.At.X, flying.At.Y);
            var layer = shot.Floor != 0 ? SceneLayers.RaisedCharacters : SceneLayers.Characters;
            var area = new RectF(x - (ProjectileSize / 2), y - (ProjectileSize / 2), ProjectileSize, ProjectileSize);
            if (sprite.IsEmpty && weapon is not null)
            {
                // An arrow without a picture is a thin shaft along the way it flies.
                var across = Math.Abs(shot.VelocityX) >= Math.Abs(shot.VelocityY);
                var (width, height) = across ? (ProjectileSize, ShaftWidth) : (ShaftWidth, ProjectileSize);
                var shaft = new RectF(x - (width / 2), y - (height / 2), width, height);
                overlays.Add(new DrawQuad(shaft, new Rgba(235, 220, 180, 255), layer, y));
            }
            else if (sprite.IsEmpty)
            {
                overlays.Add(new DrawQuad(area, new Rgba(255, 200, 80, 255), layer, y));
            }
            else
            {
                overlays.Add(new DrawSprite(sprite, area, null, layer, y, Rgba.White, SpriteFlip.None));
            }
        }
    }

    private const int MarkHalf = 560;
    private const int MarkArm = 320;
    private const int MarkWidth = 96;

    /// <summary>The target and whether it is friendly, or an empty key for none.</summary>
    public Func<(EntityKey Key, bool Friendly)> Target { get; set; } = static () => (EntityKey.Empty, false);

    /// <summary>The NPC or player drawn under a window pixel, the frontmost first.</summary>
    public EntityKey At(int x, int y, int width, int height)
    {
        var scale = Display.WorldScale(width, height, _content.Rules.TileSize);
        var camera = Camera(_player, width, height, scale);
        var worldX = camera.OriginX + (int)((long)x * camera.ZoomDenominator / camera.ZoomNumerator);
        var worldY = camera.OriginY + (int)((long)y * camera.ZoomDenominator / camera.ZoomNumerator);
        var found = EntityKey.Empty;
        var front = int.MinValue;
        foreach (var entity in _replica.Entities)
        {
            var at = Placement(entity);
            if (
                entity.Key != _player
                && Math.Abs(at.X - worldX) <= WorldUnits.PerTile / 2
                && Math.Abs(at.Y - worldY) <= WorldUnits.PerTile * 3 / 4
                && at.Y > front
            )
            {
                (found, front) = (entity.Key, at.Y);
            }
        }

        return found;
    }

    // Shape tells the two apart as well as colour: corners around a monster, two bars beside a friend.
    private void AddTargetMark(DrawListBuilder overlays)
    {
        var (key, friendly) = Target();
        if (key.IsEmpty || !_replica.TryGet(key, out var entity))
        {
            return;
        }

        var at = Placement(entity);
        var color = friendly ? new Rgba(90, 230, 120, 255) : new Rgba(240, 70, 60, 255);
        void Bar(int x, int y, int width, int height) =>
            overlays.Add(new DrawQuad(new RectF(x, y, width, height), color, SceneLayers.GroundEntities, at.Y - 1));

        foreach (var side in (ReadOnlySpan<int>)[-1, 1])
        {
            var x = side < 0 ? at.X - MarkHalf : at.X + MarkHalf - MarkWidth;
            if (friendly)
            {
                Bar(x, at.Y - MarkHalf, MarkWidth, 2 * MarkHalf);
                continue;
            }

            foreach (var end in (ReadOnlySpan<int>)[-1, 1])
            {
                var y = end < 0 ? at.Y - MarkHalf : at.Y + MarkHalf - MarkWidth;
                Bar(side < 0 ? x : x + MarkWidth - MarkArm, y, MarkArm, MarkWidth);
                Bar(x, end < 0 ? y : y + MarkWidth - MarkArm, MarkWidth, MarkArm);
            }
        }
    }

    // A character without a picture is taken to be this many art pixels tall.
    private const int PlainHeight = 16;

    private void StartVisual(in ClientEvent raised)
    {
        if (raised is SpellRaised spell)
        {
            StartCast(spell);
            return;
        }

        if (raised is not VisualCueRaised cue)
        {
            StartMoments(raised);
            return;
        }

        // Its own player saw the swing on the key press.
        if (
            (cue.Swing && cue.Subject == _player)
            || !_content.Definitions.VisualEffects.TryGet(cue.Visual, out var effect)
        )
        {
            return;
        }

        // The place and the tick are the same for every player, so two players see the same scatter.
        var seed = VisualStage.SeedFor(cue.At, cue.ServerTick);
        var standing = VisualAnchors.Standing(cue.At, PlainHeight * ArtPixel);
        // Someone who warped may not have been drawn at the new place yet.
        var at = Anchors(cue.Subject) is { } drawn && Near(drawn.Feet, cue.At) ? drawn : standing;
        var source = cue.Target == cue.Subject ? default : cue.Target;
        var sourceAt = Anchors(source);
        _visuals.Start(effect, seed, cue.Subject, at, source, sourceAt);
        Feel(effect, cue.Subject, at, source, sourceAt);
    }

    private static bool Near(WorldPosition drawn, WorldPosition told) =>
        Math.Abs(drawn.X - told.X) + Math.Abs(drawn.Y - told.Y) < 3 * WorldUnits.PerTile;

    private void Feel(
        VisualEffectDefinition effect,
        EntityKey victim,
        in VisualAnchors at,
        EntityKey attacker,
        VisualAnchors? from
    )
    {
        if (victim == EntityKey.Empty)
        {
            return;
        }

        // Stopping and knocking back take someone who did it; a flash does not.
        if (attacker != EntityKey.Empty && victim != attacker && from is { } source)
        {
            _feel.Strike(effect, victim, at.Feet, attacker, source.Feet, ArtPixel);
        }
        else
        {
            _feel.Flash(effect, victim);
        }
    }

    // The effects a game plays by itself when something happens, without being chosen anywhere.
    private void StartMoments(in ClientEvent raised)
    {
        var (moment, on, by) = Moment(raised);
        if (moment == VisualEffectMoment.None)
        {
            return;
        }

        foreach (var effect in _content.Definitions.VisualEffects.Items)
        {
            if (effect.Moment != moment || LastSeen(on) is not { } at)
            {
                continue;
            }

            var source = by == on ? default : by;
            var sourceAt = Anchors(source);
            _visuals.Start(effect, VisualStage.SeedFor(at.Feet, raised.ServerTick), on, at, source, sourceAt);
            // Nothing struck someone who was healed or missed, so they are neither stopped nor pushed.
            var struck = moment is not (VisualEffectMoment.Heal or VisualEffectMoment.Miss);
            Feel(effect, on, at, struck ? source : default, sourceAt);
            AddEffectSound(effect, on, at.Feet);
        }
    }

    private static (VisualEffectMoment Moment, EntityKey On, EntityKey By) Moment(in ClientEvent raised) =>
        raised switch
        {
            LevelUpRaised => (VisualEffectMoment.LevelUp, raised.Subject, default),
            EntityDiedRaised => (VisualEffectMoment.Death, raised.Subject, default),
            PickUpRaised => (VisualEffectMoment.PickUp, raised.Subject, default),
            DamageRaised damage => (
                damage.Outcome switch
                {
                    HitOutcome.Heal => VisualEffectMoment.Heal,
                    HitOutcome.Critical => VisualEffectMoment.Critical,
                    HitOutcome.Block => VisualEffectMoment.Block,
                    HitOutcome.Miss or HitOutcome.Dodge => VisualEffectMoment.Miss,
                    _ => VisualEffectMoment.None,
                },
                damage.Target,
                damage.Subject
            ),
            _ => default,
        };

    // Someone who has just left is shown where they were last drawn.
    private VisualAnchors? LastSeen(EntityKey key) =>
        Anchors(key)
        ?? (_shown.TryGetValue(key, out var at) ? VisualAnchors.Standing(at, PlainHeight * ArtPixel) : null);

    /// <summary>Shows the player's own swing, before the server has heard of it.</summary>
    /// <param name="self">The player.</param>
    /// <param name="visual">The effect of the worn weapon.</param>
    public void ShowSwing(EntityKey self, ContentId<VisualEffectDefinition> visual)
    {
        if (!_content.Definitions.VisualEffects.TryGet(visual, out var effect) || Anchors(self) is not { } at)
        {
            return;
        }

        _visuals.Start(effect, VisualStage.SeedFor(at.Feet, _animationTick), self, at);
        AddEffectSound(effect, self, at.Feet);
    }

    // Where a character is drawn, with the knock of a hit.
    private WorldPosition Pushed(ReplicaEntity entity)
    {
        var at = Placement(entity);
        var (x, y) = _feel.Push(entity.Key);
        return x == 0 && y == 0 ? at : new WorldPosition(Snap(at.X + x), Snap(at.Y + y));
    }

    // What a spell shows on its caster as it goes off.
    private void StartCast(in SpellRaised raised)
    {
        if (
            raised.Kind != SpellEventKind.Cast
            || !_content.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(raised.SpellId), out var spell)
            || spell.CastVisual is not { } visual
            || !_content.Definitions.VisualEffects.TryGet(visual, out var effect)
            || Anchors(raised.Subject) is not { } at
        )
        {
            return;
        }

        _visuals.Start(effect, VisualStage.SeedFor(at.Feet, raised.ServerTick), raised.Subject, at);
        AddEffectSound(effect, raised.Subject, at.Feet);
    }

    // An effect the client starts by itself brings its own sound; a cue's is heard where cues are read.
    private void AddEffectSound(VisualEffectDefinition effect, EntityKey subject, WorldPosition at)
    {
        if (effect.Sound is { } sound)
        {
            MarkSounds.Add(new MarkSound(sound, subject, at, effect.SoundDelayMs / 1000f));
        }
    }

    /// <summary>Whether effects on others are drawn with fewer particles.</summary>
    public bool LessEffects
    {
        set => _visuals.LessEffects = value;
    }

    /// <summary>Whether the screen may shake.</summary>
    public bool ScreenShake
    {
        set => _visuals.Shakes = value;
    }

    // Only what is drawn moves; clicks are still read with the steady camera.
    private CameraView Shaken(CameraView camera)
    {
        var (x, y) = _visuals.Shake(ArtPixel);
        return x == 0 && y == 0 ? camera : OverMap(camera, new WorldPosition(x, y));
    }

    private void AddEffectFlash(DrawListBuilder overlays, CameraView camera)
    {
        if (_visuals.Flash() is { } color)
        {
            var view = camera.VisibleWorld;
            overlays.Add(new DrawQuad(new RectF(view.X, view.Y, view.Width, view.Height), color, SceneLayers.Flash, 1));
        }
    }

    private int ArtPixel => Math.Max(1, WorldUnits.PerTile / _content.Rules.TileSize);

    private VisualAnchors? Anchors(EntityKey key)
    {
        if (key == EntityKey.Empty || !_replica.TryGet(key, out var entity))
        {
            return null;
        }

        var height =
            entity.Appearance.HasSprite && _content.Assets.TryGet(entity.Appearance.Sprite, out var sprite)
                ? sprite.PivotY
                : PlainHeight;
        return VisualAnchors.Standing(Placement(entity), height * ArtPixel) with
        {
            Angle = VisualAnchors.AngleOf(entity.Position.Facing),
        };
    }
}
