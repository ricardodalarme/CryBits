using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Simulation.Scheduling;
using MovementComponent = CryBits.Contracts.Components.Movement;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Ai;

/// <summary>
/// Chooses where each NPC walks: toward its target, away from it, or around at random.
/// </summary>
/// <remarks>
/// An NPC that can walk straight to its goal does. Otherwise it searches the tile grid and walks to the
/// farthest point of that path it can reach in a straight line. Searches are limited per tick and
/// spread over <see cref="ReplanInterval"/> ticks. Chasers head for different points around their
/// target, chosen by handle index, so they do not stand on one spot.
/// </remarks>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(MovementComponent),
        typeof(VitalsComponent),
        typeof(NpcState),
        typeof(Aggro),
        typeof(PathFollow),
        typeof(ZoneTransfer),
        typeof(Casting),
    ],
    Writes = [typeof(NpcState), typeof(PathFollow)],
    After = [typeof(AggroSystem)],
    Before = [typeof(CryBits.Simulation.Systems.Movement.MovementSystem)],
    Cadence = 1)]
public sealed class NpcBrainSystem : ISystem
{
    /// <summary>The farthest tile offset a wander goal is chosen at.</summary>
    public const int WanderRadiusTiles = 3;

    /// <summary>How far a fleeing NPC tries to get, in tiles.</summary>
    public const int FleeDistanceTiles = 4;

    /// <summary>The largest number of path searches one tick may run.</summary>
    public const int MaxSearchesPerTick = 8;

    /// <summary>How often a walking NPC searches again, in ticks.</summary>
    public const int ReplanInterval = 6;

    /// <summary>How often an NPC whose last search failed tries again, in ticks.</summary>
    public const int FailedPlanRetryInterval = 30;

    /// <summary>How far from its target's centre a chaser stands, in world units.</summary>
    public const int ChaseSpacing = 800;

    // Keep fallback chase slots well apart from slots already taken this tick, so blocked spots
    // do not collapse several chasers onto one boundary angle.
    private const int ChaseSlotSeparation = 4;

    private readonly List<SlotMask> _slotMasks = [];

    private MapCatalogCollision? _collision;
    private ContentSnapshot? _collisionContent;
    private int _searches;
    private long _tick;

    /// <summary>Rejects a heading count the 64-bit chase slot mask cannot represent.</summary>
    static NpcBrainSystem()
    {
        if (Heading.Count > System.Numerics.BitOperations.Log2(ulong.MaxValue) + 1)
        {
            throw new InvalidOperationException(
                "The chase slot mask stores one bit per heading and requires Heading.Count <= 64.");
        }
    }

    /// <summary>Gets the number of path searches the last tick ran.</summary>
    public int LastSearchCount => _searches;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var random = context.Random.For(context.Tick.Tick, RandomStream.Ai);
        if (!ReferenceEquals(_collisionContent, context.Content))
        {
            _collisionContent = context.Content;
            _collision = new MapCatalogCollision(context.Content.Maps);
        }

        _searches = 0;
        _tick = context.Tick.Tick.Value;
        _slotMasks.Clear();

        foreach (var handle in world.Query<NpcState, Position>())
        {
            if (!world.Has<MovementComponent>(handle)
                || !world.Has<PathFollow>(handle)
                || (world.Has<VitalsComponent>(handle) && world.Read<VitalsComponent>(handle).IsDead))
            {
                continue;
            }

            var npc = world.Read<NpcState>(handle);
            if (npc.RespawnTick != 0
                || !context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition))
            {
                continue;
            }

            var focus = ResolveFocus(world, handle);
            if (npc.Target != focus)
            {
                using var write = world.Write<NpcState>(handle);
                write.Value = npc with { Target = focus };
            }

            // A monster stands still while it prepares a spell.
            if (world.Components.TryGet<Casting>(out _) && world.Has<Casting>(handle) && world.Read<Casting>(handle).IsCasting)
            {
                ClearPath(world, handle);
                continue;
            }

            if (definition.MovementSpeed <= 0)
            {
                continue;
            }

            var position = world.Read<Position>(handle);
            var due = (context.Tick.Tick.Value + handle.Index) % ReplanInterval == 0;

            switch (definition.Behavior)
            {
                case NpcBehavior.Aggressive:
                    Chase(world, handle, position, focus, definition, due);
                    break;

                case NpcBehavior.Flee:
                    Flee(world, handle, position, focus, definition, due);
                    break;

                case NpcBehavior.Wander:
                    if (!world.Read<PathFollow>(handle).Active && random.NextInt32(60) == 0)
                    {
                        var goal = new TilePosition(
                            position.Tile.X + random.NextInt32((2 * WanderRadiusTiles) + 1) - WanderRadiusTiles,
                            position.Tile.Y + random.NextInt32((2 * WanderRadiusTiles) + 1) - WanderRadiusTiles);
                        Steer(world, handle, position, goal.ToWorldCenter(), definition, due: true);
                    }

                    break;

                default:
                    break;
            }
        }
    }

    private static EntityHandle ResolveFocus(World world, EntityHandle handle)
    {
        if (!world.Has<Aggro>(handle))
        {
            return EntityHandle.None;
        }

        var aggro = world.Read<Aggro>(handle);
        if (!aggro.HasTarget
            || !world.Entities.IsAlive(aggro.Target)
            || (world.Has<VitalsComponent>(aggro.Target) && world.Read<VitalsComponent>(aggro.Target).IsDead)
            || (world.Has<ZoneTransfer>(aggro.Target) && world.Read<ZoneTransfer>(aggro.Target).HasTarget))
        {
            return EntityHandle.None;
        }

        return aggro.Target;
    }

    private void Chase(
        World world,
        EntityHandle handle,
        in Position position,
        EntityHandle focus,
        NpcDefinition definition,
        bool due)
    {
        if (focus.IsNone || !world.Has<Position>(focus) || world.Read<Position>(focus).Map != position.Map)
        {
            ClearPath(world, handle);
            return;
        }

        var target = world.Read<Position>(focus).World;
        var goal = ChooseChaseGoal(handle, focus, position.Map, target);

        var near = (long)definition.MovementSpeed * definition.MovementSpeed;
        if (position.World.DistanceSquared(goal) <= near)
        {
            ClearPath(world, handle);
            return;
        }

        Steer(world, handle, position, goal, definition, due);
    }

    /// <summary>
    /// Picks a free, distinct spot around the chase target for this NPC, keeping the order stable by
    /// handle index and avoiding slots already reserved by earlier chasers of the same target.
    /// </summary>
    private WorldPosition ChooseChaseGoal(
        EntityHandle handle,
        EntityHandle focus,
        MapId map,
        WorldPosition target)
    {
        var slotIndex = SlotMaskIndex(focus);
        var used = _slotMasks[slotIndex].Used;
        var baseSlot = (int)(handle.Index % Heading.Count) * 11 % Heading.Count;
        var walls = new MapWalls(_collision!, map);

        var chosen = -1;
        if (!IsSlotUsed(used, baseSlot)
            && MinUsedSlotDistance(used, baseSlot) >= ChaseSlotSeparation
            && FitsSlot(walls, target, baseSlot, out _))
        {
            chosen = baseSlot;
        }
        else
        {
            chosen = FindFallbackSlot(walls, target, baseSlot, used);
        }

        if (chosen < 0)
        {
            return target;
        }

        _ = FitsSlot(walls, target, chosen, out var goal);
        _slotMasks[slotIndex] = new SlotMask(focus, used | (1UL << chosen));
        return goal;
    }

    /// <summary>Finds the closest free and fitting slot, preferring separation from already used slots.</summary>
    private static int FindFallbackSlot(IWallGrid walls, WorldPosition target, int baseSlot, ulong used)
    {
        var chosen = -1;
        var chosenDistance = int.MaxValue;
        var fallback = -1;
        var fallbackSeparation = -1;
        var fallbackDistance = int.MaxValue;

        for (var slot = 0; slot < Heading.Count; slot++)
        {
            if (IsSlotUsed(used, slot) || !FitsSlot(walls, target, slot, out _))
            {
                continue;
            }

            var distance = CircularDistance(slot, baseSlot);
            var separation = MinUsedSlotDistance(used, slot);
            if (separation >= ChaseSlotSeparation)
            {
                if (distance < chosenDistance)
                {
                    chosen = slot;
                    chosenDistance = distance;
                }
            }
            else if (separation > fallbackSeparation
                || (separation == fallbackSeparation && distance < fallbackDistance))
            {
                fallback = slot;
                fallbackSeparation = separation;
                fallbackDistance = distance;
            }
        }

        return chosen >= 0 ? chosen : fallback;
    }

    /// <summary>Determines whether a chase slot places a body on open floor around the target.</summary>
    private static bool FitsSlot(IWallGrid walls, WorldPosition target, int slot, out WorldPosition goal)
    {
        var (x, y) = new Heading((byte)(slot + 1)).Vector;
        goal = new WorldPosition(
            target.X + (x * ChaseSpacing / Heading.Scale),
            target.Y + (y * ChaseSpacing / Heading.Scale));
        return FreeMovementKernel.Fits(walls, goal, CharacterBody.Box);
    }

    // The mask has one bit per heading slot; Heading.Count is 64, matching the ulong width.
    private static bool IsSlotUsed(ulong used, int slot) => (used & (1UL << slot)) != 0;

    private static int MinUsedSlotDistance(ulong used, int slot)
    {
        var minimum = Heading.Count;
        for (var other = 0; other < Heading.Count; other++)
        {
            if (IsSlotUsed(used, other))
            {
                var distance = CircularDistance(slot, other);
                if (distance < minimum)
                {
                    minimum = distance;
                }
            }
        }

        return minimum;
    }

    private static int CircularDistance(int left, int right)
    {
        var distance = Math.Abs(left - right);
        return Math.Min(distance, Heading.Count - distance);
    }

    /// <summary>Finds or creates the reservation mask for a chase focus.</summary>
    private int SlotMaskIndex(EntityHandle focus)
    {
        for (var index = 0; index < _slotMasks.Count; index++)
        {
            if (_slotMasks[index].Focus == focus)
            {
                return index;
            }
        }

        _slotMasks.Add(new SlotMask(focus, 0));
        return _slotMasks.Count - 1;
    }

    /// <summary>The chase slots already reserved for one focus this tick.</summary>
    private readonly struct SlotMask(EntityHandle focus, ulong used)
    {
        /// <summary>The target the reservations belong to.</summary>
        public EntityHandle Focus { get; } = focus;

        /// <summary>The bit set of reserved slot indexes.</summary>
        public ulong Used { get; } = used;
    }

    private void Flee(
        World world,
        EntityHandle handle,
        in Position position,
        EntityHandle focus,
        NpcDefinition definition,
        bool due)
    {
        if (focus.IsNone || !world.Has<Position>(focus) || world.Read<Position>(focus).Map != position.Map)
        {
            ClearPath(world, handle);
            return;
        }

        if (!due && world.Read<PathFollow>(handle).Active)
        {
            return;
        }

        var threat = world.Read<Position>(focus).World;
        var dx = position.World.X - threat.X;
        var dy = position.World.Y - threat.Y;
        var across = new TilePosition(dx >= 0 ? 1 : -1, 0);
        var down = new TilePosition(0, dy >= 0 ? 1 : -1);
        var (first, second) = Math.Abs(dx) >= Math.Abs(dy) ? (across, down) : (down, across);

        if (TryRetreat(world, handle, position, first, definition)
            || TryRetreat(world, handle, position, second, definition))
        {
            return;
        }

        ClearPath(world, handle);
    }

    private bool TryRetreat(
        World world,
        EntityHandle handle,
        in Position position,
        TilePosition step,
        NpcDefinition definition)
    {
        for (var distance = FleeDistanceTiles; distance >= 1; distance--)
        {
            var goal = new TilePosition(position.Tile.X + (step.X * distance), position.Tile.Y + (step.Y * distance));
            if (!_collision!.IsBlocked(position.Map, goal))
            {
                Steer(world, handle, position, goal.ToWorldCenter(), definition, due: true);
                return true;
            }
        }

        return false;
    }

    private void Steer(
        World world,
        EntityHandle handle,
        in Position position,
        WorldPosition goal,
        NpcDefinition definition,
        bool due)
    {
        var walls = new MapWalls(_collision!, position.Map);
        if (IsStraightClear(walls, position.World, goal))
        {
            WritePath(world, handle, new PathFollow(goal, Active: true));
            return;
        }

        // A failed search leaves an inactive path at its goal, and is retried only once in a while.
        var path = world.Read<PathFollow>(handle);
        var failed = !path.Active && path != PathFollow.Empty;
        var wait = failed ? (_tick + handle.Index) % FailedPlanRetryInterval != 0 : !due && path.Active;
        if (wait || _searches >= MaxSearchesPerTick)
        {
            return;
        }

        _searches++;
        Span<Direction> steps = stackalloc Direction[NpcPathPlanner.Capacity];
        if (!NpcPathPlanner.TryPlan(
            _collision!,
            position.Map,
            position.Tile,
            goal.ToTile(),
            handle,
            steps,
            out var length,
            out var reason))
        {
            NpcDiagnostics.PlanFailed(handle, definition.Id, reason);
            WritePath(world, handle, new PathFollow(goal, Active: false));
            return;
        }

        // The own tile centre is the fallback: it lines the body up with a narrow way out.
        var waypoint = position.Tile.ToWorldCenter();
        var tile = position.Tile;
        for (var index = 0; index < length; index++)
        {
            tile += steps[index].Delta();
            var center = tile.ToWorldCenter();
            if (!IsStraightClear(walls, position.World, center))
            {
                break;
            }

            waypoint = center;
        }

        WritePath(world, handle, new PathFollow(waypoint, Active: true));
    }

    private static bool IsStraightClear(MapWalls walls, WorldPosition from, WorldPosition to)
    {
        const int Spacing = WorldUnits.PerTile / 8;
        const int MaxSamples = 256;

        var span = Math.Max(Math.Abs((long)to.X - from.X), Math.Abs((long)to.Y - from.Y));
        var samples = (int)Math.Min(MaxSamples + 1, (span / Spacing) + 1);
        if (samples > MaxSamples)
        {
            return false;
        }

        for (var sample = 1; sample <= samples; sample++)
        {
            if (!FreeMovementKernel.Fits(walls, WorldPosition.Lerp(from, to, sample, samples), CharacterBody.Box))
            {
                return false;
            }
        }

        return true;
    }

    private static void WritePath(World world, EntityHandle handle, PathFollow path)
    {
        if (world.Read<PathFollow>(handle) == path)
        {
            return;
        }

        using var write = world.Write<PathFollow>(handle);
        write.Value = path;
    }

    private static void ClearPath(World world, EntityHandle handle) => WritePath(world, handle, PathFollow.Empty);
}
