using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Game;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>The built-in travel rules: warps, respawns and direct teleports, and what a new zone resets.</summary>
/// <param name="rate">The authoritative tick rate.</param>
public sealed class ZoneTravelRules(TickRate rate) : IZoneTravel
{
    /// <inheritdoc />
    public bool TryGetRequest(ZoneState zone, EntityHandle handle, out TravelRequest request)
    {
        ArgumentNullException.ThrowIfNull(zone);
        request = default;
        if (!zone.World.Entities.IsAlive(handle)
            || !zone.World.Has<ZoneTransfer>(handle)
            || !zone.World.Read<ZoneTransfer>(handle).HasTarget)
        {
            return false;
        }

        var transfer = zone.World.Read<ZoneTransfer>(handle);
        request = new TravelRequest(transfer.TargetZone, transfer.TargetMap);
        return true;
    }

    /// <inheritdoc />
    public bool TryResolve(
        ZoneState source,
        EntityHandle handle,
        ContentSnapshot content,
        Tick tick,
        out Position destination,
        out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(content);
        refusal = null;
        var transfer = source.World.Read<ZoneTransfer>(handle);
        var from = source.World.Read<Position>(handle);

        if (transfer.State == TransferState.Committed)
        {
            // An administrative teleport or a warp effect names its destination directly, without a warp edge.
            destination = new Position(transfer.TargetMap, transfer.TargetPosition.ToWorldCenter(), from.Facing);
            return true;
        }

        if (IsRespawnPending(source.World, handle, tick))
        {
            if (TryResolveRespawn(
                    content,
                    source.World.Read<PlayerProfile>(handle),
                    source.World.Read<Spawn>(handle),
                    transfer,
                    out destination))
            {
                return true;
            }

            refusal = "the pending respawn does not match the return place";
            return false;
        }

        if (TryFindWarp(content, from, transfer, out Direction facing))
        {
            destination = new Position(transfer.TargetMap, transfer.TargetPosition.ToWorldCenter(), facing);
            return true;
        }

        destination = default;
        refusal = $"no warp leads from map {from.Map} tile {from.Tile} to that destination";
        return false;
    }

    /// <inheritdoc />
    public void Clear(ZoneState source, EntityHandle handle)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var clear = source.World.Write<ZoneTransfer>(handle);
        clear.Value = default;
    }

    /// <inheritdoc />
    public void Arrive(ZoneState target, EntityHandle handle, ContentSnapshot content, Tick tick)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(content);
        using (var write = target.World.Write<MovementState>(handle))
        {
            write.Value = new MovementState(0, write.Value.Mode, 0, Moving: false);
        }

        using (var write = target.World.Write<AttackState>(handle))
        {
            // A door does not end a fight, and the new place gives a moment of protection.
            var left = write.Value;
            write.Value = new AttackState(EntityHandle.None, 0, content.Rules.Combat.AttackCooldownTicks)
            {
                FightUntilTick = left.FightUntilTick,
                AggressionTick = left.AggressionTick,
                ProtectedUntilTick = tick.Value + ((long)content.Rules.FairPlay.ProtectionSeconds * rate.Hertz),
            };
        }

        using (var write = target.World.Write<ShopSession>(handle))
        {
            write.Value = default;
        }
    }

    // The warp at the source tile that the request names, so a client cannot ask for any destination.
    private static bool TryFindWarp(
        ContentSnapshot content,
        in Position from,
        in ZoneTransfer transfer,
        out Direction facing)
    {
        facing = from.Facing;
        if (!content.Maps.TryGet(from.Map, out var sourceMap))
        {
            return false;
        }

        foreach (var warp in sourceMap.Definition.Warps)
        {
            if (warp.From == from.Tile
                && warp.Target.Map == transfer.TargetMap
                && warp.Target.Position == transfer.TargetPosition)
            {
                facing = warp.Target.Facing;
                return true;
            }
        }

        foreach (var area in sourceMap.Definition.Areas)
        {
            if (area.Warp is { } target
                && area.Kind == MapAreaKind.Warp
                && area.Rect.Contains(from.World)
                && target.Map == transfer.TargetMap
                && target.Position == transfer.TargetPosition)
            {
                facing = target.Facing;
                return true;
            }
        }

        return false;
    }

    private static bool IsRespawnPending(World world, EntityHandle handle, Tick tick)
    {
        if (!world.Has<PlayerProfile>(handle)
            || !world.Has<VitalPools>(handle)
            || !world.Read<VitalPools>(handle).IsDead
            || !world.Has<Spawn>(handle))
        {
            return false;
        }

        var spawn = world.Read<Spawn>(handle);
        return spawn.RespawnAtTick != 0 && spawn.RespawnAtTick <= tick.Value;
    }

    private static bool TryResolveRespawn(
        ContentSnapshot content,
        in PlayerProfile profile,
        in Spawn ledger,
        in ZoneTransfer transfer,
        out Position destination)
    {
        destination = default;
        if (!content.Definitions.Classes.TryGet(profile.Class, out var classDefinition))
        {
            return false;
        }

        var place = DeathPenalty.RecordedPlace(content.Maps, classDefinition, ledger.SpawnMap, ledger.SpawnTile);
        if (place.Map != transfer.TargetMap || !IsRespawnTile(place.Position, transfer.TargetPosition))
        {
            return false;
        }

        destination = new Position(place.Map, transfer.TargetPosition.ToWorldCenter(), place.Facing);
        return true;
    }

    // Respawn may resolve to the start tile or one of its four free cardinal neighbors.
    private static bool IsRespawnTile(TilePosition start, TilePosition tile)
    {
        long dx = (long)tile.X - start.X;
        long dy = (long)tile.Y - start.Y;
        return Math.Abs(dx) + Math.Abs(dy) <= 1;
    }
}
