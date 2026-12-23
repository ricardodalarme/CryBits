using CryBits.Content.Maps;
using CryBits.Contracts.Events;
using CryBits.Core.Math;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Views;
using System.Collections.Immutable;

namespace CryBits.Client.World;

// The air of the map: darkness and lights.
internal sealed partial class WorldView
{
    // Players carry a small light, so nobody is lost in a black cave.
    private const int PlayerLightRadius = 5 * WorldUnits.PerTile / 2;

    private readonly LightField _lightField = new();
    private readonly List<LightSource> _lights = [];
    private MapContent? _litMap;
    private ImmutableArray<LightSource> _tileLights = [];

    private void AddAtmosphere(DrawListBuilder overlays, MapContent map, CameraView camera)
    {
        var darkness = map.Definition.Environment.Darkness;
        if (darkness == 0)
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
            camera.VisibleWorld,
            WorldUnits.PerTile / 4,
            LightField.Darkness(darkness),
            _lights,
            _animationTick);
    }
}
