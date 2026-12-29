using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>
/// Applies rectangular warp, event and safe areas when an entity enters them.
/// </summary>
/// <remarks>
/// The system remembers the last area each entity was inside in <see cref="MapAreaContact"/>, so an
/// area triggers once on entry and only again after the entity leaves. Areas are tested in identifier
/// order, so an overlap resolves deterministically. A warp across zones requests a zone transfer; a
/// warp inside the zone moves the entity at once; an event or safe area emits
/// <see cref="MapAreaEnteredEvent"/> for the event system.
/// </remarks>
[System(
    Name = "rpg.map_area",
    Phase = SystemPhase.Simulation,
    Reads = [typeof(Position), typeof(MapAreaContact), typeof(PlayerProfile)],
    Writes = [typeof(Position), typeof(ZoneTransfer), typeof(MapAreaContact)],
    RunsAfter = ["rpg.movement"],
    RunsBefore = ["rpg.combat"],
    Cadence = 1
)]
public sealed class MapAreaSystem : ISystem
{
    private readonly IGameDay? _day;
    private readonly VariableStore? _variables;
    private readonly IPartyQuery? _parties;

    /// <summary>Initializes the map area system.</summary>
    /// <param name="variables">Optional variable store for area condition checks.</param>
    /// <param name="parties">Optional party query for area condition checks.</param>
    /// <param name="day">The game day, for conditions that read it.</param>
    public MapAreaSystem(VariableStore? variables = null, IPartyQuery? parties = null, IGameDay? day = null)
    {
        _day = day;
        _variables = variables;
        _parties = parties;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        foreach (var handle in world.Query<Position>())
        {
            if (
                !world.Has<MapAreaContact>(handle)
                || !context.Content.Maps.TryGet(world.Read<Position>(handle).Map, out var map)
            )
            {
                continue;
            }

            var position = world.Read<Position>(handle);
            var previous = world.Read<MapAreaContact>(handle).AreaId;
            // Areas lie on the ground; a bridge passes over them.
            var area = position.Floor == Floors.Ground ? FindArea(map.Definition, position.World) : null;
            if (area is null)
            {
                if (previous != 0)
                {
                    using var leave = world.Write<MapAreaContact>(handle);
                    leave.Value = new MapAreaContact(0);
                }

                continue;
            }

            if (area.Id == previous)
            {
                continue;
            }

            if (!area.Conditions.IsDefaultOrEmpty)
            {
                var condCtx = new ConditionContext(
                    world,
                    context.Content,
                    handle,
                    variables: _variables,
                    parties: _parties,
                    random: ConditionRandom.For(context, handle, (uint)area.Id),
                    tick: context.Tick,
                    day: _day
                );
                if (!ConditionEvaluator.EvaluateAll(in condCtx, area.Conditions).Passed)
                {
                    continue;
                }
            }

            using (var write = world.Write<MapAreaContact>(handle))
            {
                write.Value = new MapAreaContact(area.Id);
            }

            if (area.Kind == MapAreaKind.Warp && area.Warp is { } warp && world.Has<PlayerProfile>(handle))
            {
                ApplyWarp(context, world, handle, position, warp);
                continue;
            }

            context.Events?.Emit(
                new MapAreaEnteredEvent(
                    handle,
                    area.Id,
                    area.Kind,
                    FixedString32.From(area.Trigger ?? string.Empty),
                    context.Tick.Tick
                )
            );
        }
    }

    private static MapArea? FindArea(MapDefinition definition, Core.Math.WorldPosition world)
    {
        var areas = definition.Areas;
        for (var index = 0; index < areas.Length; index++)
        {
            if (areas[index].Rect.Contains(world))
            {
                return areas[index];
            }
        }

        return null;
    }

    private static void ApplyWarp(
        in SystemContext context,
        World world,
        EntityHandle handle,
        in Position from,
        in WarpTarget target
    )
    {
        if (!context.Content.Maps.TryGet(target.Map, out var destination))
        {
            return;
        }

        if (
            !context.Content.Maps.TryGet(from.Map, out var source)
            || !source.Definition.SharesZoneWith(destination.Definition)
        )
        {
            if (world.Has<ZoneTransfer>(handle))
            {
                using var transfer = world.Write<ZoneTransfer>(handle);
                transfer.Value = new ZoneTransfer(
                    destination.Definition.Zone,
                    target.Map,
                    target.Position,
                    TransferState.Requested
                );
            }

            return;
        }

        var to = new Position(target.Map, target.Position.ToWorldCenter(), target.Facing);
        using (var write = world.Write<Position>(handle))
        {
            write.Value = to;
        }

        SpatialIndexSync.Reconcile(world, context.Spatial, handle, from, to);
        context.Events?.Emit(new EntityWarpedEvent(handle, from.Map, to.Map, to.Tile, context.Tick.Tick));
        ImpactCues.Appeared(context, world, handle);
    }
}
