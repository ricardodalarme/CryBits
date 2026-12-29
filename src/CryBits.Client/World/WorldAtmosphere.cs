using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Client.World;

/// <summary>The sky, weather, fog, darkness and lights of the map around the player.</summary>
internal sealed class WorldAtmosphere
{
    // Players carry a small light, so nobody is lost in a black cave.
    private const int PlayerLightRadius = 5 * WorldUnits.PerTile / 2;
    private const int SceneLightRadius = 4 * WorldUnits.PerTile;

    private readonly WorldView _view;
    private readonly LightField _lightField = new();
    private readonly List<LightSource> _lights = [];
    internal FlashGate Flashes { get; } = new();
    private readonly SkyState _sky;
    private MapContent? _litMap;
    private ImmutableArray<LightSource> _tileLights = [];
    private bool _underRoof;

    public WorldAtmosphere(WorldView view)
    {
        _view = view;
        _sky = new SkyState { Gate = Flashes };
    }

    /// <summary>Whether lightning is a soft glow that does not flicker.</summary>
    internal bool ReduceFlashing
    {
        get => _view.Effects.Visuals.ReduceFlashing;
        set => _view.Effects.SetReduceFlashing(value);
    }

    /// <summary>World ticks that had passed when the server's ticks started.</summary>
    public ulong ClockOffset { get; set; }

    /// <summary>The server's ticks per second.</summary>
    public int TickRate { get; set; } = Core.Time.TickRate.DefaultHertz;

    /// <summary>The minute of the game day, or <see langword="null"/> for a game without a clock.</summary>
    public int? MinuteOfDay =>
        _view.Content.Rules.Clock.Runs
            ? _view.Content.Rules.Clock.MinuteOfDay((ulong)(_sky.Seconds * TickRate), TickRate)
            : null;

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
            && _view.Content.Definitions.Weathers.TryGet(id, out var found)
                ? found
                : null;
        _underRoof = environment.Indoors || UnderRoof(map);
        _sky.Turn(seconds, map, wanted);
    }

    public void Add(DrawListBuilder overlays, MapContent map, CameraView camera)
    {
        var content = _view.Content;
        var environment = map.Definition.Environment;
        var view = camera.VisibleWorld;
        var pixel = Math.Max(1, WorldUnits.PerTile / content.Rules.TileSize);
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
        var night = !_underRoof && MinuteOfDay is { } minute ? content.Rules.Clock.Darkness(minute) : 0;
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

    private bool UnderRoof(MapContent map)
    {
        if (!_view.Replica.TryGet(_view.PlayerKey, out var self))
        {
            return false;
        }

        var at = _view.Placement(self);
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

    private void AddFog(DrawListBuilder overlays, WorldBounds view, int pixel, AssetId picture, float opacity)
    {
        if (_view.Content.Assets.TryGet(picture, out var descriptor))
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
        foreach (var entity in _view.Replica.Entities)
        {
            if (entity.Kind == EntityKind.Player)
            {
                var at = _view.Placement(entity);
                _lights.Add(new LightSource(at.X, at.Y, PlayerLightRadius, LightSource.Warm, Flickers: false));
            }
        }

        // A scene looks away from the player, so the light goes with what it looks at.
        if (_view.Scene is { } scene && _view.Replica.TryGet(_view.PlayerKey, out var self))
        {
            var focus = _view.FocusScene(scene, _view.Placement(self));
            _lights.Add(new LightSource(focus.X, focus.Y, SceneLightRadius, LightSource.Warm, Flickers: false));
        }

        _view.Effects.Visuals.AddLights(_lights);
        _lightField.Add(
            overlays,
            view,
            WorldUnits.PerTile / 4,
            LightField.Darkness(darkness),
            _lights,
            _view.AnimationTick
        );
    }
}
