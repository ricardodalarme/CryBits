using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Views;
using System.Collections.Immutable;

namespace CryBits.Client.World;

// The air of the map: darkness, lights, weather and fog.
internal sealed partial class WorldView
{
    // Players carry a small light, so nobody is lost in a black cave.
    private const int PlayerLightRadius = 5 * WorldUnits.PerTile / 2;

    // How long the sky takes to change its mind.
    private const float WeatherFadeSeconds = 4f;

    private readonly LightField _lightField = new();
    private readonly List<LightSource> _lights = [];
    private MapContent? _litMap;
    private ImmutableArray<LightSource> _tileLights = [];

    private MapContent? _skyMap;
    private WeatherDefinition? _weather;
    private float _weatherAmount;
    private bool _underRoof;
    private double _skySeconds;
    private long _flash = -1;

    /// <summary>What a player chose about flashing and the amount of weather.</summary>
    public bool ReduceFlashing { get; set; }

    /// <summary>World ticks that had passed when the server's ticks started.</summary>
    public ulong ClockOffset { get; set; }

    /// <summary>The server's ticks per second.</summary>
    public int TickRate { get; set; } = 30;

    /// <summary>The minute of the game day, or <see langword="null"/> for a game without a clock.</summary>
    public int? MinuteOfDay => _content.Rules.Clock.Runs
        ? _content.Rules.Clock.MinuteOfDay((ulong)(_skySeconds * TickRate), TickRate)
        : null;

    /// <summary>Whether weather draws fewer particles.</summary>
    public bool LessWeather { get; set; }

    /// <summary>The weather around the player, or <see langword="null"/> under a roof or a clear sky.</summary>
    public WeatherDefinition? Weather => _underRoof || _weatherAmount <= 0 ? null : _weather;

    /// <summary>How much of <see cref="Weather"/> is there, from 0 to 1.</summary>
    public float WeatherAmount => Weather is null ? 0 : _weatherAmount;

    /// <summary>Whether lightning struck since the last call, so thunder can follow.</summary>
    public bool TakeThunder()
    {
        if (Weather is not { LightningPerMinute: > 0 } weather)
        {
            return false;
        }

        var brightness = WeatherField.Lightning(weather.LightningPerMinute, _skySeconds, out var flash);
        if (brightness <= 0 || flash == _flash)
        {
            return false;
        }

        _flash = flash;
        return true;
    }

    /// <summary>Moves the sky on: which weather falls, and how much of it.</summary>
    public void UpdateSky(double seconds, MapContent map)
    {
        // The sky follows the server's tick, smoothed by frame time, so two players see the same moment.
        var server = (_newestTick + ClockOffset) / (double)TickRate;
        _skySeconds = Math.Abs(_skySeconds + seconds - server) > 0.5 ? server : _skySeconds + seconds;

        var environment = map.Definition.Environment;
        WeatherDefinition? wanted = WeatherForecast.Falls(map.Definition.Id, environment, (ulong)(_skySeconds * TickRate))
            && environment.Weather is { } id
            && _content.Definitions.Weathers.TryGet(id, out var found)
                ? found
                : null;
        _underRoof = environment.Indoors || UnderRoof(map);

        if (!ReferenceEquals(map, _skyMap))
        {
            // Arriving on a map finds its sky as it is.
            _skyMap = map;
            _weather = wanted;
            _weatherAmount = wanted is null ? 0 : 1;
            return;
        }

        var step = (float)(seconds / WeatherFadeSeconds);
        if (wanted is not null)
        {
            _weather = wanted;
            _weatherAmount = Math.Min(1, _weatherAmount + step);
        }
        else
        {
            _weatherAmount = Math.Max(0, _weatherAmount - step);
        }
    }

    private bool UnderRoof(MapContent map)
    {
        if (!_replica.TryGet(_player, out ReplicaEntity? self))
        {
            return false;
        }

        WorldPosition at = Placement(self);
        foreach (MapArea area in map.Definition.Areas)
        {
            if (area.Kind == MapAreaKind.Indoors
                && at.X >= area.Rect.X && at.X < area.Rect.X + area.Rect.Width
                && at.Y >= area.Rect.Y && at.Y < area.Rect.Y + area.Rect.Height)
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
            WeatherField.AddParticles(overlays, view, pixel, weather, _skySeconds, LessWeather ? amount / 3 : amount);
            flash = WeatherField.Lightning(weather.LightningPerMinute, _skySeconds, out _) * amount;
        }

        // A roof keeps out the night as well as the rain. Weather dims what is left lit, and lightning
        // opens the dark for a moment.
        var night = !_underRoof && MinuteOfDay is { } minute ? _content.Rules.Clock.Darkness(minute) : 0;
        var clear = (1f - (Math.Max(environment.Darkness, night) / 100f)) * (1f - ((weather?.Darkness ?? 0) * amount / 100f));
        var darkness = (int)Math.Round((1f - clear) * 100f * (1f - (ReduceFlashing ? 0 : flash * 0.8f)));
        AddDarkness(overlays, map, view, darkness);

        if (flash > 0)
        {
            var alpha = (byte)((ReduceFlashing ? 0.08f : 0.45f * flash) * 255f);
            overlays.Add(new DrawQuad(
                new RectF(view.X, view.Y, view.Width, view.Height),
                new Rgba(225, 232, 255, alpha),
                SceneLayers.Flash,
                0));
        }
    }

    private void AddFog(DrawListBuilder overlays, WorldBounds view, int pixel, AssetId picture, float opacity)
    {
        if (_content.Assets.TryGet(picture, out var descriptor))
        {
            WeatherField.AddFog(
                overlays, view, pixel, picture, descriptor.Width, descriptor.Height, opacity, _skySeconds);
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
        foreach (ReplicaEntity entity in _replica.Entities)
        {
            if (entity.Kind == EntityKind.Player)
            {
                WorldPosition at = Placement(entity);
                _lights.Add(new LightSource(at.X, at.Y, PlayerLightRadius, LightSource.Warm, Flickers: false));
            }
        }

        _lightField.Add(
            overlays,
            view,
            WorldUnits.PerTile / 4,
            LightField.Darkness(darkness),
            _lights,
            _animationTick);
    }
}
