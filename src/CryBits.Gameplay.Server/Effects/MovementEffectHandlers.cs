using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Determinism;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Movement;
using CryBits.Simulation.Ecs.Spatial;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>Moves the target to the effect's map tile and emits the warp fact.</summary>
internal sealed class WarpEffectHandler : IEffectHandler<WarpEffect>
{
    /// <inheritdoc />
    /// <remarks>
    /// Within a zone the entity moves at once. A player warped to another zone's map is handed to the host
    /// through a committed <c>ZoneTransfer</c>, which names its destination and needs no warp on the source
    /// tile; writing <c>Position.Map</c> here would leave the source zone simulating it on a foreign map.
    /// </remarks>
    public bool Apply(EffectContext context, WarpEffect effect)
    {
        var world = context.World;
        if (
            !world.Has<Position>(context.Target)
            || !context.Content.Maps.TryGet(effect.Map, out var map)
            || !map.Definition.Contains(effect.Position)
        )
        {
            return false;
        }

        var from = world.Read<Position>(context.Target);

        // A destination nobody fits in is refused here, so what paid for the warp is kept.
        if (
            !FreeMovementKernel.Fits(
                new MapWalls(new MapCatalogCollision(context.Content.Maps), effect.Map),
                effect.Position.ToWorldCenter(),
                CharacterBody.Box
            )
        )
        {
            return false;
        }

        if (
            !context.Content.Maps.TryGet(from.Map, out var sourceMap)
            || !sourceMap.Definition.SharesZoneWith(map.Definition)
        )
        {
            // Only players move between zones.
            if (!world.Has<ZoneTransfer>(context.Target) || !world.Has<PlayerProfile>(context.Target))
            {
                return false;
            }

            using var transfer = world.Write<ZoneTransfer>(context.Target);
            transfer.Value = new ZoneTransfer(
                map.Definition.Zone,
                effect.Map,
                effect.Position,
                TransferState.Committed
            );
            return true;
        }

        var to = new Position(effect.Map, effect.Position.ToWorldCenter(), from.Facing);
        if (to == from)
        {
            return true;
        }

        using (var write = world.Write<Position>(context.Target))
        {
            write.Value = to;
        }

        SpatialIndexSync.Reconcile(world, context.Spatial, context.Target, from, to);
        context.Events?.Emit(
            new EntityWarpedEvent(context.Target, from.Map, to.Map, effect.Position, context.Tick.Tick)
        );
        if (context.Events is not null)
        {
            foreach (var shown in context.Content.Definitions.VisualEffects.Items)
            {
                if (shown.Moment == VisualEffectMoment.Appear)
                {
                    context.Events.Emit(
                        new VisualCueEvent(
                            context.Target,
                            shown.Id,
                            to.Map,
                            to.World,
                            context.Tick.Tick,
                            context.Target
                        )
                    );
                }
            }
        }

        return true;
    }
}

/// <summary>Records where a player returns after dying.</summary>
internal sealed class SetRespawnEffectHandler : IEffectHandler<SetRespawnEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, SetRespawnEffect effect)
    {
        if (
            !context.World.Has<PlayerProfile>(context.Target)
            || !context.Content.Maps.TryGet(effect.Map, out var map)
            || !map.Definition.Contains(effect.Position)
            || !map.Definition.Copy.IsShared
        )
        {
            return false;
        }

        return RespawnPlace.Record(context.World, context.Target, effect.Map, effect.Position);
    }
}

/// <summary>Moves a target forward, stopping before anything solid.</summary>
internal sealed class DashEffectHandler : IEffectHandler<DashEffect>
{
    /// <inheritdoc />
    public bool Apply(EffectContext context, DashEffect effect)
    {
        var world = context.World;
        if (effect.Tiles <= 0 || !world.Has<Position>(context.Target))
        {
            return false;
        }

        // Whoever is held fast, or asked something by an event, goes nowhere.
        var views = world.Has<EventViews>(context.Target) ? world.Read<EventViews>(context.Target) : default;
        if (
            views.Prompt.IsOpen
            || StatusRules.HasRestriction(context.Content, world, context.Target, StatusRestriction.CannotMove)
        )
        {
            return false;
        }

        var position = world.Read<Position>(context.Target);
        var heading = position.Facing switch
        {
            Direction.Up => Heading.Up,
            Direction.Left => Heading.Left,
            Direction.Right => Heading.Right,
            _ => Heading.Down,
        };

        // The walls walking uses, so a dash ends where a walk could.
        var map = new MapWalls(new MapCatalogCollision(context.Content.Maps), position.Map);
        IWallGrid walls = world.Has<EventViews>(context.Target)
            ? new EventWalls().Set(map, context.Content, views)
            : map;
        if (world.Has<NpcState>(context.Target))
        {
            walls = new GroundOnlyWalls<IWallGrid>(walls);
        }

        var moved = false;
        for (var tiles = 0; tiles < effect.Tiles; tiles++)
        {
            var at = world.Read<Position>(context.Target);
            var to = WalkStep.Carry(walls, at, heading, WorldUnits.PerTile, cornerNudge: 0);
            if (to.World == at.World)
            {
                break;
            }

            using (var write = world.Write<Position>(context.Target))
            {
                write.Value = to;
            }

            SpatialIndexSync.Reconcile(world, context.Spatial, context.Target, at, to);
            moved = true;
            if (
                to.Tile != at.Tile
                && world.Has<PlayerProfile>(context.Target)
                && WarpTiles.TryFollow(
                    world,
                    context.Content,
                    context.Tick,
                    context.Spatial,
                    context.Events,
                    context.Variables,
                    context.Parties,
                    DeterministicRandom.Create(context.RandomSeed),
                    context.Target,
                    to,
                    context.Day
                )
            )
            {
                break;
            }
        }

        return moved;
    }
}
