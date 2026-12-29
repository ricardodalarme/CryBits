using System.Diagnostics.CodeAnalysis;
using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Client.MonoGame;
using CryBits.Client.Prediction;
using CryBits.Client.Replication;
using CryBits.Client.Settings;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Rendering.Assets;
using CryBits.Rendering.Camera;
using CryBits.Rendering.Cutscenes;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Interpolation;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Text;
using CryBits.Rendering.Views;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.World;

/// <summary>Draws the map and the replicated entities with a camera that follows the player.</summary>
internal sealed class WorldView : IDisposable
{
    internal static readonly AssetId FontPage = new(new Guid("6b1f4d52-0f0e-4f55-9a57-3c7f8a5b2d10"));

    internal ContentSnapshot Content { get; }
    internal ReplicaWorld Replica { get; }
    internal SceneBuilder Scenes { get; }
    internal SpriteBatch Batch { get; }
    private readonly SpriteBatchAdapter _adapter;
    private readonly TextureCache _textures;
    internal MonoGameRenderer Renderer { get; }
    private readonly WorldMinimap _minimap;
    private readonly Dictionary<EntityKey, WorldPosition> _shown = [];
    private readonly List<ReplicaEntity> _areaOrder = [];
    private readonly ClientEventReader _events;
    internal Func<PredictionQueue?> Prediction { get; }
    private readonly InterpolationClock _clock = new(delayTicks: 1);
    internal WorldAtmosphere Atmosphere { get; }
    internal WorldEffects Effects { get; }
    internal WorldLabelLayer LabelLayer { get; }
    internal WorldCutscenes Cutscenes { get; }
    private readonly WorldProjectiles _projectiles;
    private readonly WorldTargetMark _targetMark;

    private MapContent? _map;
    internal int FontHeight { get; }
    private ulong _newestTick;
    private double _tickRemainder;
    private bool _clockStarted;
    internal ulong AnimationTick { get; private set; }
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
        Content = content;
        Replica = replica;
        Prediction = prediction ?? (static () => null);
        _events = events.Subscribe();
        var (font, page) = LoadFont(device, interfaceFiles);
        FontHeight = font.LineHeight;
        images = new WithFontPage(images, page);
        Atmosphere = new WorldAtmosphere(this);
        Effects = new WorldEffects(this);
        LabelLayer = new WorldLabelLayer(this, FontHeight);
        Cutscenes = new WorldCutscenes(this);
        _projectiles = new WorldProjectiles(this);
        _targetMark = new WorldTargetMark(this);
        Scenes = new SceneBuilder(
            new MapSceneBuilder(content.Assets, content.Rules.TileSize),
            content.Assets,
            content.Definitions
        );
        Batch = new SpriteBatch(device);
        _adapter = new SpriteBatchAdapter(Batch);
        _textures = new TextureCache(images, new MonoGameTextureFactory(device));
        _textures.Activate(content.Revision);
        Renderer = new MonoGameRenderer(_adapter, _textures, new GraphicsState(device), new FontAtlasCatalog([font]));
        _minimap = new WorldMinimap(this, device);
    }

    internal EntityKey PlayerKey { get; set; }
    internal int ArtPixel => Math.Max(1, WorldUnits.PerTile / Content.Rules.TileSize);

    /// <summary>Interpolates the other characters, advances the prediction, and collects world feedback.</summary>
    public void Update(double seconds, EntityKey player)
    {
        PlayerKey = player;
        if (Prediction() is { } predicted)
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
            AnimationTick += elapsedTicks;
            Effects.HoldStopped(elapsedTicks);
        }

        Effects.AdvanceFeel(seconds);
        Cutscenes.Follow(seconds);
        LabelLayer.Update(seconds);
        while (_events.TryRead(out var raised))
        {
            if (raised is ReplicaResetRaised)
            {
                _clockStarted = false;
                _shown.Clear();
                Effects.ResetFromReplica();
            }

            if (raised is EntityDespawnedRaised)
            {
                Effects.EntityDespawned(raised.Subject);
            }

            if (Effects.Delayed(raised))
            {
                continue;
            }

            Effects.Record(raised);
            Effects.StartVisual(raised);
            LabelLayer.Show(raised);
        }

        Effects.Land(seconds);

        ulong newest = 0;
        foreach (var entity in Replica.Entities)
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

        foreach (var entity in Replica.Entities)
        {
            Effects.Track(entity);
            if (_clockStarted && entity.PositionHistory.HasSamples)
            {
                _shown[entity.Key] = _clock.Resolve(entity.PositionHistory.Samples).World;
            }
            else
            {
                _shown[entity.Key] = entity.Position.World;
            }
        }

        foreach (var entity in Replica.Entities)
        {
            Effects.ObserveMarks(entity);
        }

        Effects.Advance(seconds);
    }

    public void Draw(MapContent map, EntityKey player, int width, int height)
    {
        PlayerKey = player;
        _map = map;
        Effects.Visuals.Viewer = player;
        var scale = Display.WorldScale(width, height, Content.Rules.TileSize);
        var camera = Cutscenes.Shake(Effects.Shaken(Camera(player, width, height, scale)));

        var overlays = new DrawListBuilder();
        foreach (var entity in Replica.Entities)
        {
            // Ground items carry no appearance; they show their item's icon.
            if (
                entity.GroundItem is { } ground
                && !entity.Appearance.HasSprite
                && Content.Definitions.Items.TryGet(ground.Item, out var item)
            )
            {
                var at = Placement(entity);
                var lightRadius = RarityFeedback.GroundLightRadius(Content.Definitions, item);
                if (lightRadius > 0 && RarityFeedback.GroundLightColor(Content.Definitions, item) is { } light)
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
        _targetMark.Add(overlays);
        AddEvents(overlays, map);
        _projectiles.Add(overlays);
        var seen = camera.VisibleWorld;
        Effects.Visuals.Draw(overlays, ArtPixel, Content.Assets, new RectF(seen.X, seen.Y, seen.Width, seen.Height));
        Atmosphere.Add(overlays, map, camera);
        Effects.AddFlash(overlays, camera);
        var frame = Scenes.Build(
            new SceneBuildRequest
            {
                Map = map,
                Revision = Content.Revision,
                Camera = camera,
                Actors = Replica.Entities,
                AnimationTick = AnimationTick,
                AnimationCue = Effects.CueFor,
                Placement = Effects.Pushed,
                Floor = FloorOf,
                Flash = entity => Effects.Feel.FlashOf(entity.Key),
                Overlays = overlays.Build(),
                Puppets = Cutscenes.Puppets,
                Hidden = Cutscenes.Hidden,
            }
        );
        Renderer.Draw(frame);
        if (Cutscenes.Scene is { } scene)
        {
            Cutscenes.Draw(scene, width, height);
        }
        else
        {
            LabelLayer.Draw(camera, player, width, height);
        }
    }

    private void AddGroundAreas(DrawListBuilder overlays)
    {
        _areaOrder.Clear();
        foreach (var entity in Replica.Entities)
        {
            if (entity.Area is not null)
            {
                _areaOrder.Add(entity);
            }
        }

        _areaOrder.Sort(static (left, right) => left.Key.Value.CompareTo(right.Key.Value));
        var now = Replica.LastServerTick > long.MaxValue ? long.MaxValue : (long)Replica.LastServerTick;
        var friends = Replica.TryGet(PlayerKey, out var self) ? self.FriendlyAreas : AreaFriends.Empty;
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

        foreach (var entity in Replica.Entities)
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
        var focus = Replica.TryGet(player, out var self) ? Placement(self) : default;
        if (Cutscenes.Scene is { } scene)
        {
            focus = Cutscenes.Focus(scene, focus);
        }

        // Screen pixels per world unit, as a fraction so that any tile size stays exact.
        // A scene may bring the picture closer or farther, in percent.
        var zoom = Cutscenes.Scene is { } playing
            ? (int)Math.Round(CutsceneStage.Zoom(playing, Cutscenes.SceneTicks))
            : 100;
        var numerator = scale * Content.Rules.TileSize * zoom;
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
    internal CameraView OverMap(CameraView camera, WorldPosition shake = default) =>
        _map is { } map
            ? camera.KeptInside(WorldBounds.FromTiles(map.Definition.Bounds), ArtPixel, shake)
            : camera.WithOrigin(new WorldPosition(camera.OriginX + shake.X, camera.OriginY + shake.Y));

    internal WorldPosition FocusScene(CutsceneDefinition scene, WorldPosition player) => Cutscenes.Focus(scene, player);

    internal WorldPosition? ShownAt(EntityKey key) => _shown.TryGetValue(key, out var at) ? at : null;

    /// <summary>Renders the corner minimap texture when visible, or returns <see langword="null"/>.</summary>
    public Texture2D? Picture(Interface.Portrait portrait) => _minimap.Picture(portrait);

    public Texture2D? RenderMinimap(MapContent map, EntityKey player, Maps.MinimapWindow window, int interfaceScale) =>
        _minimap.RenderMinimap(map, player, window, interfaceScale);

    /// <summary>Renders the map window's picture when it is open, or returns <see langword="null"/>.</summary>
    public Texture2D? RenderWholeMap(MapContent map, EntityKey player, Maps.MapWindow window, int interfaceScale) =>
        _minimap.RenderWholeMap(map, player, window, interfaceScale);

    public void Dispose()
    {
        _minimap.Dispose();
        _textures.Dispose();
        _adapter.Dispose();
        Batch.Dispose();
    }

    // The player is drawn where the prediction has them, so also on the floor it has them on.
    private int FloorOf(IRenderActor entity) =>
        entity.Key == PlayerKey && Prediction() is { } predicted ? predicted.Position.Floor : entity.Position.Floor;

    /// <summary>Where an entity is drawn this frame, on a whole art pixel so nothing shimmers.</summary>
    public WorldPosition Placement(IRenderActor entity)
    {
        if (entity.Key == PlayerKey && Prediction() is { } predicted)
        {
            var predictedAt = predicted.RenderWorldPosition;
            return new WorldPosition(Snap(predictedAt.X), Snap(predictedAt.Y));
        }

        return _shown.TryGetValue(entity.Key, out var at)
            ? new WorldPosition(Snap(at.X), Snap(at.Y))
            : entity.Position.World;
    }

    // The first world unit of the art pixel a position falls in.
    internal int Snap(int units)
    {
        var tile = Content.Rules.TileSize;
        var pixel = Math.Floor((double)units * tile / WorldUnits.PerTile);
        return (int)Math.Ceiling(pixel * WorldUnits.PerTile / tile);
    }

    /// <summary>Whether ordinary hits under a twentieth of the target's health show no number.</summary>
    public bool HideSmallNumbers
    {
        get => LabelLayer.HideSmallNumbers;
        set => LabelLayer.HideSmallNumbers = value;
    }

    /// <summary>The quest mark an NPC shows the local player, or empty.</summary>
    public Func<ContentId<NpcDefinition>, string>? QuestMark { get; set; }

    /// <summary>Looks up the localized words floating over characters; unset uses English.</summary>
    public Func<string, string, string>? Words { get; set; }

    /// <summary>Whether lightning is a soft glow that does not flicker.</summary>
    public bool ReduceFlashing
    {
        get => Atmosphere.ReduceFlashing;
        set => Atmosphere.ReduceFlashing = value;
    }

    /// <summary>World ticks that had passed when the server's ticks started.</summary>
    public ulong ClockOffset
    {
        get => Atmosphere.ClockOffset;
        set => Atmosphere.ClockOffset = value;
    }

    /// <summary>The server's ticks per second.</summary>
    public int TickRate
    {
        get => Atmosphere.TickRate;
        set => Atmosphere.TickRate = value;
    }

    /// <summary>The minute of the game day, or <see langword="null"/> for a game without a clock.</summary>
    public int? MinuteOfDay => Atmosphere.MinuteOfDay;

    /// <summary>Whether weather draws fewer particles.</summary>
    public bool LessWeather
    {
        get => Atmosphere.LessWeather;
        set => Atmosphere.LessWeather = value;
    }

    /// <summary>The weather around the player, or <see langword="null"/> under a roof or a clear sky.</summary>
    public WeatherDefinition? Weather => Atmosphere.Weather;

    /// <summary>How much of <see cref="Weather"/> is there, from 0 to 1.</summary>
    public float WeatherAmount => Atmosphere.WeatherAmount;

    /// <summary>Whether lightning struck since the last call, so thunder can follow.</summary>
    public bool TakeThunder() => Atmosphere.TakeThunder();

    /// <summary>Moves the sky on: the time, which weather falls, and how much of it.</summary>
    /// <param name="seconds">Real seconds since the last frame.</param>
    /// <param name="map">The map the player is on.</param>
    /// <param name="serverTick">The tick of the newest snapshot, moving or not.</param>
    public void UpdateSky(double seconds, MapContent map, ulong serverTick) =>
        Atmosphere.UpdateSky(seconds, map, serverTick);

    /// <summary>The scene being watched, or <see langword="null"/>.</summary>
    public CutsceneDefinition? Scene => Cutscenes.Scene;

    /// <summary>The line someone says in the scene now.</summary>
    public DialogueStep? SceneLine => Cutscenes.SceneLine;

    /// <summary>The sounds the scene plays, until they are taken.</summary>
    public List<AssetId> SceneSounds => Cutscenes.SceneSounds;

    /// <summary>The music the scene put in place of the map's, or <see langword="null"/>.</summary>
    public AssetId? SceneMusic => Cutscenes.SceneMusic;

    /// <summary>A text of a scene, with the watcher's name put in.</summary>
    public string SceneWords(LocalizationKey key) => Cutscenes.Words(key);

    // The pictures of the event pages the player sees, one on each tile an event covers.
    private void AddEvents(DrawListBuilder overlays, MapContent map)
    {
        if (!Replica.TryGet(PlayerKey, out var self) || self.Events.Map != map.Definition.Id)
        {
            return;
        }

        var events = map.Definition.Events;
        foreach (var seen in self.Events.Seen)
        {
            if (
                seen.Placement >= events.Length
                || !Content.Definitions.Events.TryGet(events[seen.Placement].Event, out var definition)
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

    internal string Localized(LocalizationKey key) => Content.Localization.TryGet(key, out var text) ? text : key.Value;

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

    /// <summary>The sounds of the marks reached since the last read; the game plays and clears them.</summary>
    public List<MarkSound> MarkSounds => Effects.MarkSounds;

    /// <summary>Whether the character's walk plays its own step sounds.</summary>
    public bool HasOwnSteps(EntityKey key) => Effects.HasOwnSteps(key);

    /// <summary>The seconds from an attacker starting to strike until the blow lands.</summary>
    public double HitDelaySeconds(EntityKey attacker) => Effects.HitDelaySeconds(attacker);

    /// <summary>The seconds a damage or what it shows waits: only a blow that reaches its target has a marked step.</summary>
    public double HitDelaySeconds(in ClientEvent raised) => Effects.HitDelaySeconds(raised);

    /// <summary>The target and whether it is friendly, or an empty key for none.</summary>
    public Func<(EntityKey Key, bool Friendly)> Target
    {
        get => _targetMark.Target;
        set => _targetMark.Target = value;
    }

    /// <summary>The NPC or player drawn under a window pixel, the frontmost first.</summary>
    public EntityKey At(int x, int y, int width, int height)
    {
        var scale = Display.WorldScale(width, height, Content.Rules.TileSize);
        var camera = Camera(PlayerKey, width, height, scale);
        var worldX = camera.OriginX + (int)((long)x * camera.ZoomDenominator / camera.ZoomNumerator);
        var worldY = camera.OriginY + (int)((long)y * camera.ZoomDenominator / camera.ZoomNumerator);
        var found = EntityKey.Empty;
        var front = int.MinValue;
        foreach (var entity in Replica.Entities)
        {
            var at = Placement(entity);
            if (
                entity.Key != PlayerKey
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

    /// <summary>Shows the player's own swing, before the server has heard of it.</summary>
    /// <param name="self">The player.</param>
    /// <param name="visual">The effect of the worn weapon.</param>
    public void ShowSwing(EntityKey self, ContentId<VisualEffectDefinition> visual) => Effects.ShowSwing(self, visual);

    /// <summary>Whether effects on others are drawn with fewer particles.</summary>
    public bool LessEffects
    {
        set => Effects.LessEffects = value;
    }

    /// <summary>Whether the screen may shake.</summary>
    public bool ScreenShake
    {
        set => Effects.ScreenShake = value;
    }
}
