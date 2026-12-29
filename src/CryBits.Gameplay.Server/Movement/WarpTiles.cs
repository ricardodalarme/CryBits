using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;

namespace CryBits.Gameplay.Server.Movement;

/// <summary>What happens to a character that comes onto a warp tile, by walking or by dashing.</summary>
internal static class WarpTiles
{
    /// <summary>Takes the first warp on the tile whose conditions pass.</summary>
    /// <returns><see langword="true"/> when the character was moved or asked for another zone.</returns>
    public static bool TryFollow(
        World world,
        ContentSnapshot content,
        TickContext tick,
        ZoneSpatialIndex spatial,
        EventBuffer? events,
        VariableStore? variables,
        IPartyQuery? parties,
        DeterministicRandom random,
        EntityHandle handle,
        in Position from,
        IGameDay? day = null
    )
    {
        // Warps lie on the ground: walking over one on a bridge does nothing.
        if (from.Floor != Floors.Ground || !content.Maps.TryGet(from.Map, out var source))
        {
            return false;
        }

        foreach (var warp in source.Definition.Warps)
        {
            if (warp.From != from.Tile || !content.Maps.TryGet(warp.Target.Map, out var target))
            {
                continue;
            }

            if (!warp.Conditions.IsDefaultOrEmpty)
            {
                var condCtx = new ConditionContext(
                    world,
                    content,
                    handle,
                    variables: variables,
                    parties: parties,
                    random: random,
                    tick: tick,
                    day: day
                );
                if (!ConditionEvaluator.EvaluateAll(in condCtx, warp.Conditions).Passed)
                {
                    continue;
                }
            }

            if (!source.Definition.SharesZoneWith(target.Definition))
            {
                // Another zone owns that map: the host moves the character between ticks.
                if (world.Has<ZoneTransfer>(handle))
                {
                    using var transfer = world.Write<ZoneTransfer>(handle);
                    transfer.Value = new ZoneTransfer(
                        target.Definition.Zone,
                        warp.Target.Map,
                        warp.Target.Position,
                        TransferState.Requested
                    );
                }

                return true;
            }

            var to = new Position(warp.Target.Map, warp.Target.Position.ToWorldCenter(), warp.Target.Facing);
            using (var write = world.Write<Position>(handle))
            {
                write.Value = to;
            }

            SpatialIndexSync.Reconcile(world, spatial, handle, from, to);
            events?.Emit(new EntityWarpedEvent(handle, from.Map, to.Map, to.Tile, tick.Tick));
            if (events is not null)
            {
                foreach (var shown in content.Definitions.VisualEffects.Items)
                {
                    if (shown.Moment == VisualEffectMoment.Appear)
                    {
                        events.Emit(new VisualCueEvent(handle, shown.Id, to.Map, to.World, tick.Tick, handle));
                    }
                }
            }

            return true;
        }

        return false;
    }
}
