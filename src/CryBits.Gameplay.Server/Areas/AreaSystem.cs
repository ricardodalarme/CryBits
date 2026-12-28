using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Areas;

/// <summary>
/// Runs persistent ground areas: their warning, pulses, entering and leaving effects, growth, movement
/// and following. Effects are handed to the effect system through <see cref="EffectRequest"/>, with
/// the area's source as the attacker, so kill credit and combat rules stay in one place.
/// </summary>
/// <remarks>
/// <para>
/// The system runs in <see cref="SystemPhase.Simulation"/> after spells and before effects, so a spell
/// that leaves an area can create and pulse it in the same tick. Areas are transient zone entities and
/// are removed when their pulses run out or their source dies or leaves the map. Nothing about an area
/// is saved, so a restart leaves no stale copies behind.
/// </para>
/// <para>
/// An area is created complete at one call site outside any query, because the structural command buffer
/// can only add components to an entity that already exists, and the area needs its placement, server
/// state and public view before any other system sees it. Destruction is staged through the structural
/// buffer when one exists, while the spatial entry is removed and the contact cleared immediately, so a
/// one-pulse area removed in the same tick never leaves a dead handle behind. The public
/// <see cref="AreaView"/> component is replicated to clients, while <see cref="AreaState"/> stays
/// server-only. Contacts and pulses use the spatial index to find nearby characters instead of scanning
/// the whole world.
/// </para>
/// </remarks>
[System(
    Name = "rpg.areas",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(VitalPools),
        typeof(AreaState),
        typeof(AreaContact),
        typeof(AreaFriends),
        typeof(NpcState),
        typeof(PlayerProfile),
        typeof(ActiveStatuses),
        typeof(AttackState),
        typeof(ProgressionState),
        typeof(CutsceneWatch),
        typeof(NpcMind),
        typeof(HiddenNpcs),
        typeof(DialogueSession),
        typeof(ShopSession),
        typeof(BankSession),
        typeof(CraftingSession),
    ],
    Writes = [typeof(Position), typeof(AreaState), typeof(AreaContact), typeof(AreaView), typeof(AreaFriends)],
    RunsAfter = ["rpg.spells", "rpg.dialogue", "rpg.cutscenes", "rpg.level_rewards"],
    RunsBefore = ["rpg.effects", "rpg.events"],
    Cadence = 1
)]
public sealed class AreaSystem : ISystem
{
    private readonly IPartyQuery? _parties;
    private readonly List<EntityHandle> _removing = [];
    private readonly List<EntityHandle> _staged = [];
    private readonly List<EntityHandle> _candidates = [];
    private readonly List<EntityHandle> _entities = [];
    private readonly List<EntityHandle> _players = [];
    private readonly Dictionary<EntityHandle, AreaContact> _nextContacts = [];
    private MapCatalogCollision? _collision;
    private ContentSnapshot? _content;

    /// <summary>Initializes the area system.</summary>
    /// <param name="parties">The parties used to decide who an area affects, or <see langword="null"/> for no parties.</param>
    public AreaSystem(IPartyQuery? parties = null)
    {
        _parties = parties;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var tick = context.Tick.Tick.Value;
        _staged.Clear();
        if (!ReferenceEquals(_content, context.Content))
        {
            _content = context.Content;
            _collision = new MapCatalogCollision(context.Content.Maps);
        }

        if (context.Commands is { } commands)
        {
            var requests = commands.Get<AreaSpawnRequest>();
            var spawnIndex = 0;
            for (var index = 0; index < requests.Length; index++)
            {
                if (Create(context, world, requests[index], tick, ref spawnIndex))
                {
                    spawnIndex++;
                }
            }
        }

        Cleanup(context, world);
        UpdateContacts(context, world, tick);
        Pulse(context, world, tick);
        UpdateFriends(context, world);
    }

    /// <summary>Keeps each player's replicated friendly-area list in step with ownership and party.</summary>
    private void UpdateFriends(in SystemContext context, World world)
    {
        _players.Clear();
        foreach (var player in world.Query<PlayerProfile>())
        {
            _players.Add(player);
        }

        for (var playerIndex = 0; playerIndex < _players.Count; playerIndex++)
        {
            var player = _players[playerIndex];
            var next = AreaFriends.Empty;
            if (world.Has<Position>(player))
            {
                var map = world.Read<Position>(player).Map;
                foreach (var area in world.Query<AreaState, Position>())
                {
                    if (Contains(_staged, area))
                    {
                        continue;
                    }

                    var state = world.Read<AreaState>(area);
                    if (
                        state.Source.IsNone
                        || !world.Has<Position>(state.Source)
                        || world.Read<Position>(state.Source).Map != map
                        || world.Read<Position>(area).Map != map
                        || (state.Source != player && !InParty(world, player, state.Source))
                    )
                    {
                        continue;
                    }

                    if (
                        state.Source != player
                        && context.Content.Definitions.Areas.TryGet(state.Definition, out var areaDefinition)
                        && areaDefinition.IsTrap
                        && StatusRules.HasRestriction(context.Content, world, state.Source, StatusRestriction.Invisible)
                    )
                    {
                        continue;
                    }

                    next = next.With(world.Entities.Key(area));
                }
            }

            if (world.Has<AreaFriends>(player))
            {
                var current = world.Read<AreaFriends>(player);
                if (next.IsEmpty && current.Count > 0)
                {
                    next = current.WithoutAll();
                }

                if (!current.Equals(next))
                {
                    using var write = world.Write<AreaFriends>(player);
                    write.Value = next;
                }
            }
            else if (!next.IsEmpty)
            {
                _ = world.Add(player, next);
            }
        }
    }

    private bool Create(
        in SystemContext context,
        World world,
        in AreaSpawnRequest request,
        long tick,
        ref int spawnIndex
    )
    {
        if (
            !context.Content.Definitions.Areas.TryGet(request.Definition, out var definition)
            || (!request.Source.IsNone && !world.Entities.IsAlive(request.Source))
            || (
                definition.IsTrap
                && (
                    request.Source.IsNone
                    || TrapRules.AtLimit(world, request.Definition, request.Source, definition.MaxPerOwner, _staged)
                )
            )
        )
        {
            return false;
        }

        var key = DeterministicEntityKeys.ForArea(
            context.Tick.WorldSeed,
            context.Random.Zone,
            context.Tick.Tick,
            spawnIndex
        );
        var handle = world.Create(key);
        var position = new Position(request.Map, request.At, request.Facing, request.Floor);
        var warningUntil = Delay(tick, Math.Max(0, definition.WarningTicks));
        var state = new AreaState(
            request.Definition,
            request.Source,
            definition.Shape,
            definition.RadiusTiles,
            definition.LengthTiles,
            definition.WidthTiles,
            definition.HeightTiles,
            warningUntil,
            warningUntil,
            definition.Pulses == 0 ? -1 : definition.Pulses,
            tick
        );
        world.Add(handle, position);
        world.Add(handle, state);
        world.Add(handle, ViewOf(state, definition));
        context.Spatial.Add(handle, position, collidable: false);
        context.Events?.Emit(
            new AreaSpawnedEvent(
                handle,
                request.Source,
                request.Definition,
                request.Map,
                request.At,
                request.Facing,
                request.Floor,
                context.Tick.Tick
            )
        );
        return true;
    }

    /// <summary>Follows sources, removes dead or departed sources, and clears ended areas.</summary>
    private void Cleanup(in SystemContext context, World world)
    {
        _removing.Clear();
        foreach (var area in world.Query<AreaState, Position>())
        {
            if (Contains(_staged, area))
            {
                continue;
            }

            var state = world.Read<AreaState>(area);
            if (!context.Content.Definitions.Areas.TryGet(state.Definition, out var definition))
            {
                _removing.Add(area);
                continue;
            }

            var position = world.Read<Position>(area);
            if (!SourceValid(world, state.Source, position.Map))
            {
                _removing.Add(area);
                continue;
            }

            if (!definition.FollowCaster || state.Source.IsNone)
            {
                continue;
            }

            var sourcePosition = world.Read<Position>(state.Source);
            if (sourcePosition != position)
            {
                using (var write = world.Write<Position>(area))
                {
                    write.Value = sourcePosition;
                }

                SpatialIndexSync.Reconcile(world, context.Spatial, area, position, sourcePosition);
            }
        }

        RemoveMarked(context, world);
    }

    /// <summary>Tracks which active areas each living character is inside and queues enter/leave effects.</summary>
    private void UpdateContacts(in SystemContext context, World world, long tick)
    {
        _removing.Clear();
        _entities.Clear();
        _nextContacts.Clear();
        foreach (var entity in world.Query<Position, VitalPools>())
        {
            _entities.Add(entity);
            _nextContacts[entity] = AreaContact.Empty;
        }

        foreach (var area in world.Query<AreaState, Position>())
        {
            if (Contains(_staged, area))
            {
                continue;
            }

            var state = world.Read<AreaState>(area);
            if (
                tick < state.WarningUntilTick
                || state.PulsesLeft == 0
                || !context.Content.Definitions.Areas.TryGet(state.Definition, out var definition)
            )
            {
                continue;
            }

            var targets = definition.IsTrap ? AreaTargets.Enemies : definition.Targets;
            var areaPosition = world.Read<Position>(area);
            var bounds = BoundsOf(areaPosition, state);
            if (bounds.IsEmpty)
            {
                continue;
            }

            context.Spatial.QueryAabb(areaPosition.Map, bounds, _candidates);
            for (var index = 0; index < _candidates.Count; index++)
            {
                var entity = _candidates[index];
                if (
                    !world.Has<Position>(entity)
                    || !world.Has<VitalPools>(entity)
                    || world.Read<VitalPools>(entity).IsDead
                )
                {
                    continue;
                }

                var position = world.Read<Position>(entity);
                if (
                    position.Map != areaPosition.Map
                    || !Floors.Meet(context.Content.Maps, areaPosition, position)
                    || !AreaGeometry.Contains(
                        state.Shape,
                        areaPosition,
                        state.RadiusTiles,
                        state.LengthTiles,
                        state.WidthTiles,
                        state.HeightTiles,
                        position.World
                    )
                    || !Affects(context, world, state.Source, targets, entity)
                )
                {
                    continue;
                }

                _nextContacts[entity] = _nextContacts[entity].With(area);
            }
        }

        for (var entityIndex = 0; entityIndex < _entities.Count; entityIndex++)
        {
            var entity = _entities[entityIndex];
            var previous = world.Has<AreaContact>(entity) ? world.Read<AreaContact>(entity) : AreaContact.Empty;
            var contact = _nextContacts[entity];
            var oldAreas = previous.Areas;
            for (var index = 0; index < oldAreas.Length; index++)
            {
                var old = oldAreas[index];
                if (contact.Contains(old))
                {
                    continue;
                }

                if (world.Entities.IsAlive(old) && world.Has<AreaState>(old))
                {
                    var oldState = world.Read<AreaState>(old);
                    if (context.Content.Definitions.Areas.TryGet(oldState.Definition, out var oldDefinition))
                    {
                        Enqueue(
                            context,
                            world,
                            old,
                            oldState.Source,
                            entity,
                            oldState.Definition,
                            oldDefinition.LeaveEffects,
                            AreaEffectPhase.Left
                        );
                    }
                }
            }

            var newAreas = contact.Areas;
            for (var index = 0; index < newAreas.Length; index++)
            {
                var area = newAreas[index];
                if (previous.Contains(area))
                {
                    continue;
                }

                var state = world.Read<AreaState>(area);
                if (context.Content.Definitions.Areas.TryGet(state.Definition, out var definition))
                {
                    if (definition.IsTrap)
                    {
                        if (
                            tick >= state.NextPulseTick
                            && tick >= state.WarningUntilTick
                            && !Contains(_removing, area)
                            && TrapMayHurt(context, world, state.Source, entity, definition)
                        )
                        {
                            TriggerTrap(world, area, state, definition, tick);
                            Enqueue(
                                context,
                                world,
                                area,
                                state.Source,
                                entity,
                                state.Definition,
                                definition.EnterEffects,
                                AreaEffectPhase.Entered
                            );
                        }
                    }
                    else
                    {
                        Enqueue(
                            context,
                            world,
                            area,
                            state.Source,
                            entity,
                            state.Definition,
                            definition.EnterEffects,
                            AreaEffectPhase.Entered
                        );
                    }
                }
            }

            if (contact.Equals(previous))
            {
                continue;
            }

            if (world.Has<AreaContact>(entity))
            {
                using var write = world.Write<AreaContact>(entity);
                write.Value = contact;
            }
            else if (!contact.IsEmpty)
            {
                // Added directly so a one-pulse area removed later in this tick can clear the contact
                // before the boundary applies; a staged add would carry its dead handle for a tick.
                _ = world.Add(entity, contact);
            }
        }

        RemoveMarked(context, world);
    }

    /// <summary>Pulses active areas, applies stay effects and advances growth or movement.</summary>
    private void Pulse(in SystemContext context, World world, long tick)
    {
        _removing.Clear();
        foreach (var area in world.Query<AreaState, Position>())
        {
            var state = world.Read<AreaState>(area);
            if (
                Contains(_staged, area)
                || !context.Content.Definitions.Areas.TryGet(state.Definition, out var definition)
                || definition.IsTrap
                || tick < state.WarningUntilTick
                || state.PulsesLeft == 0
                || tick < state.NextPulseTick
            )
            {
                continue;
            }

            var targets = definition.Targets;
            var areaPosition = world.Read<Position>(area);
            var bounds = BoundsOf(areaPosition, state);
            if (!bounds.IsEmpty)
            {
                context.Spatial.QueryAabb(areaPosition.Map, bounds, _candidates);
                for (var index = 0; index < _candidates.Count; index++)
                {
                    var entity = _candidates[index];
                    if (
                        !world.Has<Position>(entity)
                        || !world.Has<VitalPools>(entity)
                        || world.Read<VitalPools>(entity).IsDead
                    )
                    {
                        continue;
                    }

                    var position = world.Read<Position>(entity);
                    if (
                        position.Map != areaPosition.Map
                        || !Floors.Meet(context.Content.Maps, areaPosition, position)
                        || !AreaGeometry.Contains(
                            state.Shape,
                            areaPosition,
                            state.RadiusTiles,
                            state.LengthTiles,
                            state.WidthTiles,
                            state.HeightTiles,
                            position.World
                        )
                        || !Affects(context, world, state.Source, targets, entity)
                    )
                    {
                        continue;
                    }

                    Enqueue(
                        context,
                        world,
                        area,
                        state.Source,
                        entity,
                        state.Definition,
                        definition.StayEffects,
                        AreaEffectPhase.Stayed
                    );
                }
            }

            var next = state;
            var ended = false;
            if (state.PulsesLeft > 0)
            {
                var remaining = state.PulsesLeft - 1;
                if (remaining == 0)
                {
                    ended = true;
                }
                else
                {
                    next = next with
                    {
                        PulsesLeft = remaining,
                        NextPulseTick = Delay(tick, Math.Max(1, definition.PulseIntervalTicks)),
                    };
                }
            }
            else
            {
                next = next with { NextPulseTick = Delay(tick, Math.Max(1, definition.PulseIntervalTicks)) };
            }

            if (ended)
            {
                _removing.Add(area);
                continue;
            }

            if (definition.GrowPerPulseTiles > 0)
            {
                var grow = definition.GrowPerPulseTiles;
                next = next with
                {
                    RadiusTiles = Math.Min(AreaDefinition.MaxTiles, next.RadiusTiles + grow),
                    LengthTiles = Math.Min(AreaDefinition.MaxTiles, next.LengthTiles + grow),
                    WidthTiles = Math.Min(AreaDefinition.MaxTiles, next.WidthTiles + grow),
                    HeightTiles = Math.Min(AreaDefinition.MaxTiles, next.HeightTiles + grow),
                };
            }

            if (definition.MovePerPulseTiles > 0)
            {
                var position = world.Read<Position>(area);
                var moved = Move(position, definition.MovePerPulseTiles);
                if (moved != position)
                {
                    using (var write = world.Write<Position>(area))
                    {
                        write.Value = moved;
                    }

                    SpatialIndexSync.Reconcile(world, context.Spatial, area, position, moved);
                }
            }

            if (!next.Equals(state))
            {
                using (var write = world.Write<AreaState>(area))
                {
                    write.Value = next;
                }

                var view = ViewOf(next, definition);
                if (world.Has<AreaView>(area))
                {
                    using var write = world.Write<AreaView>(area);
                    write.Value = view;
                }
                else
                {
                    world.Add(area, view);
                }
            }
        }

        RemoveMarked(context, world);
    }

    private bool TrapMayHurt(
        in SystemContext context,
        World world,
        EntityHandle source,
        EntityHandle target,
        AreaDefinition definition
    )
    {
        if (definition.EnterEffects.IsDefaultOrEmpty)
        {
            return true;
        }

        var hostile = false;
        foreach (var effect in definition.EnterEffects)
        {
            if (IsHostile(effect, context.Content))
            {
                hostile = true;
                break;
            }
        }

        if (!hostile)
        {
            return true;
        }

        return !source.IsNone
            && world.Entities.IsAlive(source)
            && FightRules.MayHurt(context.Content, world, context.Tick, source, target, _parties, out _);
    }

    private void TriggerTrap(World world, EntityHandle area, in AreaState state, AreaDefinition definition, long tick)
    {
        var remaining = state.PulsesLeft;
        if (remaining > 0)
        {
            remaining--;
            if (remaining == 0)
            {
                // RemoveMarked destroys it after this contact pass, so every new contact of this tick sees it spent.
                _removing.Add(area);
                return;
            }
        }

        var next = state with
        {
            PulsesLeft = remaining,
            NextPulseTick = Delay(tick, Math.Max(1, definition.PulseIntervalTicks)),
        };
        using (var write = world.Write<AreaState>(area))
        {
            write.Value = next;
        }

        var view = ViewOf(next, definition);
        if (world.Has<AreaView>(area))
        {
            using var write = world.Write<AreaView>(area);
            write.Value = view;
        }
        else
        {
            _ = world.Add(area, view);
        }
    }

    private Position Move(in Position position, int tiles)
    {
        var current = position;
        var step = position.Facing.Delta();
        for (var index = 0; index < tiles; index++)
        {
            var nextX = current.World.X + (step.X * WorldUnits.PerTile);
            var nextY = current.World.Y + (step.Y * WorldUnits.PerTile);
            if (step.X == 0 && step.Y == 0)
            {
                break;
            }

            var next = new WorldPosition(nextX, nextY);
            // Walls and map bounds block every floor, so a raised-floor area cannot cross them.
            if (_collision!.IsBlocked(current.Map, next.ToTile()))
            {
                break;
            }

            current = current with { World = next };
        }

        return current;
    }

    private void RemoveMarked(in SystemContext context, World world)
    {
        for (var index = 0; index < _removing.Count; index++)
        {
            Remove(context, world, _removing[index]);
        }

        _removing.Clear();
    }

    private void Remove(in SystemContext context, World world, EntityHandle area)
    {
        if (!world.Entities.IsAlive(area) || Contains(_staged, area))
        {
            return;
        }

        var state = world.Read<AreaState>(area);
        _ = context.Content.Definitions.Areas.TryGet(state.Definition, out var definition);
        var map = world.Has<Position>(area) ? world.Read<Position>(area).Map : default;
        var liveSource =
            !state.Source.IsNone
            && world.Entities.IsAlive(state.Source)
            && world.Has<Position>(state.Source)
            && world.Read<Position>(state.Source).Map == map
            && !(world.Has<VitalPools>(state.Source) && world.Read<VitalPools>(state.Source).IsDead);
        var source = liveSource ? state.Source : EntityHandle.None;
        foreach (var entity in world.Query<AreaContact>())
        {
            var contact = world.Read<AreaContact>(entity);
            if (!contact.Contains(area))
            {
                continue;
            }

            if (definition is not null && !(world.Has<VitalPools>(entity) && world.Read<VitalPools>(entity).IsDead))
            {
                Enqueue(
                    context,
                    world,
                    area,
                    source,
                    entity,
                    state.Definition,
                    definition.LeaveEffects,
                    AreaEffectPhase.Left,
                    allowHostile: liveSource
                );
            }

            using var write = world.Write<AreaContact>(entity);
            write.Value = contact.Without(area);
        }

        if (world.Has<Position>(area))
        {
            var position = world.Read<Position>(area);
            if (SpatialIndexSync.IsIndexed(context.Spatial, area, position.Map, position.Tile))
            {
                context.Spatial.Remove(area);
            }
        }

        _staged.Add(area);
        if (context.Structural is { } structural)
        {
            structural.Destroy(new DestroyEntityCommand(area));
        }
        else
        {
            _ = world.Destroy(area);
        }
    }

    private static AreaView ViewOf(in AreaState state, AreaDefinition definition) =>
        new(
            state.Definition,
            state.Shape,
            state.RadiusTiles,
            state.LengthTiles,
            state.WidthTiles,
            state.HeightTiles,
            state.CreatedTick,
            state.WarningUntilTick,
            state.NextPulseTick,
            definition.PulseIntervalTicks,
            state.PulsesLeft,
            definition.Targets
        );

    private static TileRect BoundsOf(in Position anchor, in AreaState state)
    {
        if (!anchor.Facing.IsCardinal() && state.Shape is AreaShape.Line or AreaShape.Cone)
        {
            return TileRect.Zero;
        }

        const long Unit = WorldUnits.PerTile;
        var x = (long)anchor.World.X;
        var y = (long)anchor.World.Y;
        long minX;
        long minY;
        long maxX;
        long maxY;
        switch (state.Shape)
        {
            case AreaShape.Circle:
                var radius = state.RadiusTiles * Unit;
                minX = x - radius;
                maxX = x + radius;
                minY = y - radius;
                maxY = y + radius;
                break;

            case AreaShape.Rectangle:
                var halfWidth = state.WidthTiles * Unit / 2;
                var halfHeight = state.HeightTiles * Unit / 2;
                minX = x - halfWidth;
                maxX = x + halfWidth;
                minY = y - halfHeight;
                maxY = y + halfHeight;
                break;

            case AreaShape.Line:
                var length = state.LengthTiles * Unit;
                var half = state.WidthTiles * Unit / 2;
                var delta = anchor.Facing.Delta();
                if (delta.X > 0)
                {
                    minX = x;
                    maxX = x + length;
                    minY = y - half;
                    maxY = y + half;
                }
                else if (delta.X < 0)
                {
                    minX = x - length;
                    maxX = x;
                    minY = y - half;
                    maxY = y + half;
                }
                else if (delta.Y > 0)
                {
                    minX = x - half;
                    maxX = x + half;
                    minY = y;
                    maxY = y + length;
                }
                else
                {
                    minX = x - half;
                    maxX = x + half;
                    minY = y - length;
                    maxY = y;
                }

                break;

            default:
                var reach = state.LengthTiles * Unit;
                minX = x - reach;
                maxX = x + reach;
                minY = y - reach;
                maxY = y + reach;
                break;
        }

        var low = new WorldPosition(Clamp(minX), Clamp(minY)).ToTile();
        var high = new WorldPosition(Clamp(maxX), Clamp(maxY)).ToTile();
        return new TileRect(low.X, low.Y, high.X - low.X + 1, high.Y - low.Y + 1);
    }

    private static int Clamp(long value) =>
        value <= int.MinValue ? int.MinValue
        : value >= int.MaxValue ? int.MaxValue
        : (int)value;

    private static bool SourceValid(World world, EntityHandle source, MapId map)
    {
        if (source.IsNone)
        {
            return true;
        }

        if (!world.Entities.IsAlive(source) || !world.Has<Position>(source))
        {
            return false;
        }

        if (world.Has<VitalPools>(source) && world.Read<VitalPools>(source).IsDead)
        {
            return false;
        }

        return world.Read<Position>(source).Map == map;
    }

    private bool Affects(
        in SystemContext context,
        World world,
        EntityHandle source,
        AreaTargets targets,
        EntityHandle target
    )
    {
        if (target == source)
        {
            return targets != AreaTargets.Enemies;
        }

        return targets switch
        {
            AreaTargets.Enemies => IsOpponent(context, world, source, target),
            AreaTargets.Allies => IsAlly(world, source, target),
            _ => true,
        };
    }

    private bool IsOpponent(in SystemContext context, World world, EntityHandle source, EntityHandle target)
    {
        if (
            target == source
            || StatusRules.HasRestriction(context.Content, world, target, StatusRestriction.Untargetable)
        )
        {
            return false;
        }

        if (source.IsNone)
        {
            return true;
        }

        if (world.Has<NpcState>(source))
        {
            return world.Has<PlayerProfile>(target);
        }

        return world.Has<NpcState>(target)
            || (
                world.Has<PlayerProfile>(target)
                && FightRules.MayHurt(context.Content, world, context.Tick, source, target, _parties, out _)
            );
    }

    private bool IsAlly(World world, EntityHandle source, EntityHandle target)
    {
        if (target == source)
        {
            return true;
        }

        if (source.IsNone)
        {
            return false;
        }

        if (world.Has<NpcState>(source))
        {
            return world.Has<NpcState>(target);
        }

        return world.Has<PlayerProfile>(target) && InParty(world, source, target);
    }

    private bool InParty(World world, EntityHandle left, EntityHandle right)
    {
        if (_parties is null || !_parties.TryGetParty(world.Entities.Key(left), out var party))
        {
            return false;
        }

        var other = world.Entities.Key(right);
        for (var index = 0; index < party.MemberCount; index++)
        {
            if (party.MemberAt(index).Equals(other))
            {
                return true;
            }
        }

        return false;
    }

    private static void Enqueue(
        in SystemContext context,
        World world,
        EntityHandle area,
        EntityHandle source,
        EntityHandle target,
        ContentId<AreaDefinition> definition,
        ImmutableArray<Effect> effects,
        AreaEffectPhase phase,
        bool allowHostile = true
    )
    {
        if (
            effects.IsDefaultOrEmpty
            || (world.Has<VitalPools>(target) && world.Read<VitalPools>(target).IsDead)
            || context.Commands is not { } commands
        )
        {
            return;
        }

        var queued = false;
        for (var index = 0; index < effects.Length; index++)
        {
            if (!allowHostile && IsHostile(effects[index], context.Content))
            {
                continue;
            }

            commands.Add(new EffectRequest(source, target, effects[index]));
            queued = true;
        }

        if (queued)
        {
            context.Events?.Emit(new AreaEffectEvent(area, source, target, definition, phase, context.Tick.Tick));
        }
    }

    private static bool IsHostile(Effect effect, ContentSnapshot content) =>
        effect
            is DamageEffect
                or DrainEffect
                or TakeItemEffect
                or ChangeClassEffect
                or ResetStatsEffect
                or RemoveStatusEffect
                or WarpEffect
        || effect is ChangeVitalEffect { Amount: < 0 }
        || effect is SetVariableEffect { Operation: VariableOperation.Subtract }
        || (
            effect is ApplyStatusEffect apply
            && StatusRules.FindByKey(content, apply.Status) is { Polarity: StatusPolarity.Negative }
        );

    private static bool Contains(List<EntityHandle> handles, EntityHandle wanted)
    {
        for (var index = 0; index < handles.Count; index++)
        {
            if (handles[index] == wanted)
            {
                return true;
            }
        }

        return false;
    }

    private static long Delay(long tick, long delay) => tick > long.MaxValue - delay ? long.MaxValue : tick + delay;
}
