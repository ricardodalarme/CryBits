using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Combat;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Summons;

/// <summary>
/// Creates summons requested by spell effects, scripts and modules, and removes them when their time ends,
/// they are defeated, or their owner dies, changes map, leaves or disconnects.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in <see cref="SystemPhase.PostSimulation"/> after death and threat processing. Creation and
/// removal use the same deterministic entity-key domain and direct world create/add API as NPC spawning,
/// because a summon needs all its components before any later phase sees it. The entity is destroyed through
/// the structural buffer when the zone has one, or directly in a graph without a phase boundary.
/// </para>
/// <para>
/// A summon owns no saved state: it is a transient creature of its zone, so a restart leaves no copy behind,
/// and the owner's connection or transfer removes it in the next tick. The per-owner limit is enforced again
/// here for direct requests and for several requests in one tick.
/// </para>
/// </remarks>
[System(
    Name = "rpg.summons",
    Phase = SystemPhase.PostSimulation,
    Reads = [
        typeof(Position),
        typeof(VitalPools),
        typeof(NpcState),
        typeof(SummonState),
        typeof(PlayerProfile),
        typeof(ZoneTransfer),
    ],
    Writes = [
        typeof(Position),
        typeof(MovementState),
        typeof(VitalPools),
        typeof(NpcState),
        typeof(SummonState),
        typeof(Aggro),
        typeof(AttackState),
        typeof(PathFollow),
        typeof(NpcMind),
        typeof(Casting),
    ],
    RunsAfter = ["rpg.death", "rpg.npc_respawn", "rpg.threat"],
    Cadence = 1
)]
public sealed class SummonSystem : ISystem
{
    private const int PlacementTries = 3;

    private readonly List<EntityHandle> _removing = [];
    private MapCatalogCollision? _collision;
    private ContentSnapshot? _content;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var tick = context.Tick.Tick.Value;
        _removing.Clear();
        if (!ReferenceEquals(_content, context.Content))
        {
            _content = context.Content;
            _collision = new MapCatalogCollision(context.Content.Maps);
        }

        RemoveEnded(context, world, tick);
        if (context.Commands is { } commands)
        {
            var requests = commands.Get<SummonRequest>();
            if (requests.Length == 0)
            {
                return;
            }

            var created = 0;
            for (var index = 0; index < requests.Length; index++)
            {
                if (Create(context, world, tick, requests[index], ref created))
                {
                    created++;
                }
            }
        }
    }

    private void RemoveEnded(in SystemContext context, World world, long tick)
    {
        foreach (var handle in world.Query<SummonState>())
        {
            var state = world.Read<SummonState>(handle);
            SummonEndReason? reason = null;
            if (!context.Content.Definitions.Summons.TryGet(state.Definition, out _))
            {
                reason = SummonEndReason.Removed;
            }
            else if (!world.Has<Position>(handle))
            {
                reason = SummonEndReason.Removed;
            }
            else if (
                !world.Has<VitalPools>(handle)
                || world.Read<VitalPools>(handle).IsDead
                || (world.Has<NpcState>(handle) && world.Read<NpcState>(handle).RespawnTick != 0)
            )
            {
                reason = SummonEndReason.Defeated;
            }
            else if (tick >= state.ExpiresAtTick)
            {
                reason = SummonEndReason.Expired;
            }
            else if (!SummonRules.OwnerValid(world, state, world.Read<Position>(handle)))
            {
                reason = SummonEndReason.OwnerGone;
            }

            if (reason is not { } ended)
            {
                continue;
            }

            Remove(context, world, handle, state, ended);
        }
    }

    private bool Create(in SystemContext context, World world, long tick, in SummonRequest request, ref int created)
    {
        if (
            !context.Content.Definitions.Summons.TryGet(request.Definition, out var definition)
            || !context.Content.Definitions.Npcs.TryGet(definition.Npc, out var template)
            || request.Owner.IsNone
            || !world.Entities.IsAlive(request.Owner)
            || !world.Has<Position>(request.Owner)
            || world.Read<Position>(request.Owner).Map != request.Map
            || (world.Has<VitalPools>(request.Owner) && world.Read<VitalPools>(request.Owner).IsDead)
            || (world.Has<ZoneTransfer>(request.Owner) && world.Read<ZoneTransfer>(request.Owner).HasTarget)
            || SummonRules.ActiveCount(world, request.Definition, request.Owner, tick, _removing)
                >= definition.MaxPerOwner
        )
        {
            return false;
        }

        var anchor = request.At.ToTile();
        if (!TryPlace(request.Map, anchor, out var tile))
        {
            return false;
        }

        var key = DeterministicEntityKeys.ForSummon(
            context.Tick.WorldSeed,
            context.Random.Zone,
            context.Tick.Tick,
            created
        );
        var worldPosition = tile.ToWorldCenter();
        var position = new Position(request.Map, worldPosition, request.Facing, request.Floor);
        var expiresAt =
            tick > long.MaxValue - definition.DurationTicks ? long.MaxValue : tick + definition.DurationTicks;
        var state = new SummonState(
            request.Definition,
            request.Owner,
            world.Entities.Key(request.Owner),
            expiresAt,
            definition.Order
        );
        var handle = world.Create(key);
        world.Add(handle, position);
        world.Add(handle, new MovementState(0, MovementMode.Walk, Math.Max(template.MovementSpeed, 0), Moving: false));
        world.Add(
            handle,
            new VitalPools(template.Vitals.Hp, template.Vitals.Mp, template.Vitals.MaxHp, template.Vitals.MaxMp)
        );
        world.Add(handle, new NpcState(template.Id, EntityHandle.None, SummonState.SpawnIndex, 0));
        world.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        world.Add(handle, new AttackState(EntityHandle.None, 0, context.Content.Rules.Combat.AttackCycleTicks));
        world.Add(handle, PathFollow.Empty);
        world.Add(handle, NpcMind.Empty);
        if (template.Weapon is { Shape: WeaponShape.Projectile })
        {
            world.Add(handle, Casting.Empty);
        }

        world.Add(handle, state);
        context.Spatial.Add(handle, position, collidable: false);
        context.Events?.Emit(
            new SummonSpawnedEvent(
                handle,
                request.Owner,
                request.Definition,
                expiresAt,
                request.Map,
                worldPosition,
                context.Tick.Tick
            )
        );
        return true;
    }

    private bool TryPlace(MapId map, TilePosition anchor, out TilePosition tile)
    {
        var collision = _collision!;
        if (collision.IsInBounds(map, anchor) && !collision.IsBlocked(map, anchor, EntityHandle.None))
        {
            tile = anchor;
            return true;
        }

        for (var ring = 1; ring <= PlacementTries; ring++)
        {
            for (var y = -ring; y <= ring; y++)
            {
                for (var x = -ring; x <= ring; x++)
                {
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) != ring)
                    {
                        continue;
                    }

                    var candidate = new TilePosition(anchor.X + x, anchor.Y + y);
                    if (collision.IsInBounds(map, candidate) && !collision.IsBlocked(map, candidate, EntityHandle.None))
                    {
                        tile = candidate;
                        return true;
                    }
                }
            }
        }

        tile = default;
        return false;
    }

    private void Remove(
        in SystemContext context,
        World world,
        EntityHandle handle,
        in SummonState state,
        SummonEndReason reason
    )
    {
        _removing.Add(handle);
        if (world.Has<Position>(handle))
        {
            var position = world.Read<Position>(handle);
            if (SpatialIndexSync.IsIndexed(context.Spatial, handle, position.Map, position.Tile))
            {
                context.Spatial.Remove(handle);
            }
        }

        context.Events?.Emit(
            new SummonEndedEvent(
                handle,
                state.HasOwner && world.Entities.IsAlive(state.Owner) ? state.Owner : EntityHandle.None,
                state.Definition,
                reason,
                context.Tick.Tick
            )
        );
        if (context.Structural is { } structural)
        {
            structural.Destroy(new DestroyEntityCommand(handle));
        }
        else
        {
            _ = world.Destroy(handle);
        }
    }
}
