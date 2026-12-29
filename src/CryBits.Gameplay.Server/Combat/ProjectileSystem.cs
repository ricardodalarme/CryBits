using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Spells;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Combat;

/// <summary>
/// The one system that moves every projectile in flight, whether a spell or a weapon shot, and tells
/// the feature that launched it what it hit or where it ended.
/// </summary>
/// <remarks>
/// <para>
/// A shot advances in steps of at most a quarter tile, so none passes through a wall or a character.
/// The system changes only the <see cref="Casting"/> component and adds one
/// <see cref="ProjectileResult"/> per hit or ending to the command buffer. The combat system applies
/// weapon results and the spell system applies spell results in the same tick.
/// </para>
/// </remarks>
[System(
    Name = "rpg.projectiles",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(Casting),
        typeof(VitalPools),
        typeof(NpcState),
        typeof(PlayerProfile),
        typeof(ActiveStatuses),
        typeof(StatusImmunity),
        typeof(SummonState),
        typeof(NpcMind),
        typeof(AttackState),
        typeof(ProgressionState),
        typeof(HiddenNpcs),
        typeof(DialogueSession),
    ],
    Writes = [typeof(Casting)],
    RunsAfter = ["rpg.movement", "rpg.map_area"],
    RunsBefore = ["rpg.combat"],
    Cadence = 1
)]
public sealed class ProjectileSystem(IPartyQuery? parties = null, PlaceRegistry? places = null) : IDescribedSystem
{
    private const int Step = WorldUnits.PerTile / 4;

    private readonly IPartyQuery? _parties = parties;
    private readonly PlaceRegistry _places = places ?? PlaceRegistry.Empty;
    private MapCatalogCollision? _collision;
    private ContentSnapshot? _content;

    /// <inheritdoc />
    public SystemDescriptor CreateDescriptor(
        bool enforceWrites = false,
        string? name = null,
        string? stage = null,
        IReadOnlyList<string>? afterNames = null
    ) =>
        SystemDescriptor
            .FromInstance(this, name, stage, enforceWrites, afterNames)
            .WithAdditionalAccess(alsoReads: _places.SessionComponents);

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        if (!ReferenceEquals(_content, context.Content))
        {
            _content = context.Content;
            _collision = new MapCatalogCollision(context.Content.Maps);
        }

        foreach (var shooter in world.Query<Casting, Position>())
        {
            var casting = world.Read<Casting>(shooter);
            var changed = false;
            for (var index = 0; index < Casting.ProjectileCapacity; index++)
            {
                var shot = casting.Projectiles[index];
                if (shot.IsEmpty)
                {
                    continue;
                }

                var moved = Fly(context, world, shooter, shot);
                if (moved.Equals(shot))
                {
                    continue;
                }

                casting = casting.WithProjectile(index, moved);
                changed = true;
            }

            if (changed)
            {
                using var write = world.Write<Casting>(shooter);
                write.Value = casting;
            }
        }
    }

    private Projectile Fly(in SystemContext context, World world, EntityHandle shooter, Projectile shot)
    {
        if (context.Content.Definitions.Items.TryGet(new ContentId<ItemDefinition>(shot.Source), out var item))
        {
            return FlyWeapon(context, world, shooter, shot, item.Weapon);
        }

        if (context.Content.Definitions.Npcs.TryGet(new ContentId<NpcDefinition>(shot.Source), out var npc))
        {
            return FlyWeapon(context, world, shooter, shot, npc.Weapon);
        }

        return FlySpell(context, world, shooter, shot);
    }

    /// <summary>Moves one weapon shot; returns an empty one when it is spent.</summary>
    private Projectile FlyWeapon(
        in SystemContext context,
        World world,
        EntityHandle shooter,
        Projectile shot,
        WeaponProfile? profile
    )
    {
        // Fight rules compare the two characters, so a shot ends when its shooter leaves the map.
        if (profile is null || world.Read<Position>(shooter).Map != shot.Map)
        {
            return default;
        }

        var speed = profile.ProjectileSpeed;
        for (var travelled = 0; travelled < speed && shot.Remaining > 0; )
        {
            var length = Math.Min(Step, Math.Min(speed - travelled, shot.Remaining));
            travelled += length;
            var next = new WorldPosition(
                shot.X + (shot.VelocityX * length / speed),
                shot.Y + (shot.VelocityY * length / speed)
            );

            // A shot from a bridge flies over the walls of the ground.
            if (
                shot.Floor == Floors.Ground
                    ? _collision!.IsBlocked(shot.Map, next.ToTile())
                    : !_collision!.IsInBounds(shot.Map, next.ToTile())
            )
            {
                End(
                    context,
                    shooter,
                    shot.Source,
                    new Position(shot.Map, new WorldPosition(shot.X, shot.Y), Direction.None, shot.Floor)
                );
                return default;
            }

            shot = shot with { X = next.X, Y = next.Y, Remaining = shot.Remaining - length };
            var struck = FirstInTheWay(
                context,
                world,
                shooter,
                new Position(shot.Map, next, Direction.None, shot.Floor)
            );
            if (!struck.IsNone)
            {
                context.Commands?.Add(new ProjectileResult(shooter, shot.Source, struck, default));
                return default;
            }
        }

        if (shot.Remaining > 0)
        {
            return shot;
        }

        End(
            context,
            shooter,
            shot.Source,
            new Position(shot.Map, new WorldPosition(shot.X, shot.Y), Direction.None, shot.Floor)
        );
        return default;
    }

    /// <summary>Moves one spell shot; returns an empty one when it is spent.</summary>
    private Projectile FlySpell(in SystemContext context, World world, EntityHandle shooter, Projectile shot)
    {
        if (!context.Content.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(shot.Source), out var spell))
        {
            return default;
        }

        // Fight rules compare the two characters, so a shot ends when its caster leaves the map.
        var map = shot.Map;
        if (world.Read<Position>(shooter).Map != map)
        {
            return default;
        }

        if (
            !shot.Target.IsNone
            && world.Entities.IsAlive(shot.Target)
            && world.Has<Position>(shot.Target)
            && world.Read<Position>(shot.Target) is var chased
            && chased.Map == map
        )
        {
            var (x, y) = Velocity(chased.World.X - shot.X, chased.World.Y - shot.Y, spell.ProjectileSpeed);
            shot = shot with { VelocityX = x, VelocityY = y };
        }

        var speed = spell.ProjectileSpeed;
        for (var travelled = 0; travelled < speed && shot.Remaining > 0; )
        {
            var length = Math.Min(Step, Math.Min(speed - travelled, shot.Remaining));
            travelled += length;
            var next = new WorldPosition(
                shot.X + (shot.VelocityX * length / speed),
                shot.Y + (shot.VelocityY * length / speed)
            );
            if (
                shot.Floor == Floors.Ground
                    ? _collision!.IsBlocked(map, next.ToTile())
                    : !_collision!.IsInBounds(map, next.ToTile())
            )
            {
                End(
                    context,
                    shooter,
                    shot.Source,
                    new Position(map, new WorldPosition(shot.X, shot.Y), Direction.None, shot.Floor)
                );
                return default;
            }

            shot = shot with { X = next.X, Y = next.Y, Remaining = shot.Remaining - length };
            var struck = NearestSpellTarget(
                context,
                world,
                shooter,
                new Position(map, next, Direction.None, shot.Floor),
                shot.LastHit
            );
            if (struck.IsNone)
            {
                continue;
            }

            if (spell.RadiusTiles > 0)
            {
                End(context, shooter, shot.Source, new Position(map, next, Direction.None, shot.Floor));
                return default;
            }

            context.Commands?.Add(new ProjectileResult(shooter, shot.Source, struck, default));
            shot = shot with { Hits = (short)(shot.Hits - 1), LastHit = struck };
            if (shot.Hits <= 0)
            {
                return default;
            }
        }

        if (shot.Remaining > 0)
        {
            return shot;
        }

        End(
            context,
            shooter,
            shot.Source,
            new Position(map, new WorldPosition(shot.X, shot.Y), Direction.None, shot.Floor)
        );
        return default;
    }

    private EntityHandle FirstInTheWay(in SystemContext context, World world, EntityHandle shooter, Position shot)
    {
        var found = EntityHandle.None;
        var closest = long.MaxValue;
        foreach (var target in world.Query<Position, VitalPools>())
        {
            if (target == shooter || world.Read<VitalPools>(target).IsDead)
            {
                continue;
            }

            var position = world.Read<Position>(target);
            if (
                !Targeting.MayHarm(
                    context.Content,
                    world,
                    context.Tick,
                    shooter,
                    target,
                    _parties,
                    HarmRule.Shot,
                    out _,
                    _places
                )
                || !Targeting.InShape(
                    context.Content,
                    null,
                    shot,
                    AreaShape.Circle,
                    radiusTiles: 0,
                    lengthTiles: 0,
                    widthTiles: 0,
                    heightTiles: 0,
                    position,
                    ShapeSight.Floors,
                    slackUnits: Targeting.HitRadius
                )
            )
            {
                continue;
            }

            long x = position.World.X - shot.World.X;
            long y = position.World.Y - shot.World.Y;
            var distance = (x * x) + (y * y);
            if (distance >= closest)
            {
                continue;
            }

            (found, closest) = (target, distance);
        }

        return found;
    }

    private EntityHandle NearestSpellTarget(
        in SystemContext context,
        World world,
        EntityHandle shooter,
        Position at,
        EntityHandle lastHit
    )
    {
        var found = EntityHandle.None;
        var closest = long.MaxValue;
        foreach (var other in world.Query<Position, VitalPools>())
        {
            if (
                other == lastHit
                || world.Read<VitalPools>(other).IsDead
                || !Targeting.MayHarm(
                    context.Content,
                    world,
                    context.Tick,
                    shooter,
                    other,
                    _parties,
                    HarmRule.Spell,
                    out _,
                    _places
                )
            )
            {
                continue;
            }

            var position = world.Read<Position>(other);
            if (
                !Targeting.InShape(
                    context.Content,
                    _collision,
                    at,
                    AreaShape.Circle,
                    radiusTiles: 0,
                    lengthTiles: 0,
                    widthTiles: 0,
                    heightTiles: 0,
                    position,
                    ShapeSight.LineOfSight,
                    slackUnits: Targeting.HitRadius
                )
            )
            {
                continue;
            }

            long dx = position.World.X - at.World.X;
            long dy = position.World.Y - at.World.Y;
            var distance = (dx * dx) + (dy * dy);
            if (found.IsNone || distance < closest || (distance == closest && other.CompareTo(found) < 0))
            {
                (found, closest) = (other, distance);
            }
        }

        return found;
    }

    private static void End(in SystemContext context, EntityHandle shooter, Guid source, Position at) =>
        context.Commands?.Add(new ProjectileResult(shooter, source, EntityHandle.None, at));

    private static (int X, int Y) Velocity(long x, long y, int speed)
    {
        var length = IntegerMath.Sqrt((x * x) + (y * y));
        return length == 0 ? (0, speed) : ((int)(x * speed / length), (int)(y * speed / length));
    }
}
