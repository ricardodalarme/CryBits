using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Formulas;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Statuses;
using CryBits.Gameplay.Server.Summons;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Combat;

/// <summary>
/// The authoritative melee combat system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// The system resolves <see cref="Attack"/> requests with the integer tunables of
/// <see cref="CombatRules"/> and a named <see cref="RandomStream.Combat"/> draw.
/// Damage is <c>max(1, base + strength - endurance defence)</c>, multiplied by the critical multiplier
/// on a critical hit. Every value is an <see cref="int"/> or a widened <see cref="long"/> during the
/// intermediate steps, so the result is identical on every host.
/// </para>
/// <para>
/// A successful attack writes the victim's vitals and the attacker's cooldown state and emits
/// <see cref="DamageDealtEvent"/>. A lethal hit only reduces hit points to zero: death, loot, and
/// experience are PostSimulation facts owned by <see cref="Death.DeathSystem"/> and the later domain
/// packages. Rejected attacks never write the attacker's combat component, so a rejected request can
/// neither consume nor reset the cooldown.
/// </para>
/// <para>
/// A player's strength and endurance use the same derivation as the maximum vital pools: class base,
/// allocated points, and equipment modifiers (ADR-045). An NPC keeps its authored definition stats.
/// </para>
/// </remarks>
[System(
    Name = "rpg.combat",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(NpcMind),
        typeof(Position),
        typeof(VitalPools),
        typeof(AttackState),
        typeof(ProgressionState),
        typeof(NpcState),
        typeof(PlayerProfile),
        typeof(EquipmentState),
        typeof(DialogueSession),
        typeof(ShopSession),
        typeof(ActiveStatuses),
        typeof(Casting),
        typeof(SummonState),
    ],
    Writes = [typeof(VitalPools), typeof(AttackState), typeof(Position), typeof(ActiveStatuses), typeof(Casting)],
    RunsAfter = ["rpg.movement"],
    Cadence = 1
)]
public sealed class CombatSystem : ISystem
{
    /// <summary>The parts-per-thousand denominator used by the combat rules.</summary>
    public const int PerMille = 1000;

    // NPC swings are not client commands; any non-zero sequence satisfies the command contract.
    private const uint NpcSequence = 1;

    // A shot advances in steps of at most a quarter tile, so none passes through a wall or a character.
    private const int ShotStep = WorldUnits.PerTile / 4;
    private const int ShotRadius = WorldUnits.PerTile / 2;

    private readonly List<(long Distance, EntityHandle Target)> _struck = [];
    private readonly IPartyQuery? _parties;
    private readonly VariableStore? _variables;
    private MapCatalogCollision? _collision;
    private string? _formulaText;
    private Formula? _formula;
    private ContentSnapshot? _collisionContent;

    /// <summary>Initializes the combat system.</summary>
    /// <param name="parties">The parties, or <see langword="null"/> when the host has none.</param>
    /// <param name="variables">The variable store for <c>var.*</c> and <c>world.*</c> in damage formulas, or <see langword="null"/>.</param>
    public CombatSystem(IPartyQuery? parties = null, VariableStore? variables = null)
    {
        _parties = parties;
        _variables = variables;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var rules = context.Content.Rules.Combat;
        if (!ReferenceEquals(_collisionContent, context.Content))
        {
            _collisionContent = context.Content;
            _collision = new MapCatalogCollision(context.Content.Maps);
        }

        // One generator per tick: every hit consumes the next draw of the tick's AttackState stream in
        // command order. Deriving it inside the loop would replay the first draw.
        var random = context.Random.For(context.Tick.Tick, RandomStream.Combat);

        // Shots already flying move first, so a new one starts to fly on the next tick.
        MoveShots(context, world, rules, ref random);
        ResolvePendingHits(context, world, rules, ref random);

        if (context.Commands is { } commands)
        {
            var pending = commands.Get<PlayerCommand<Attack>>();
            for (var i = 0; i < pending.Length; i++)
            {
                var command = pending[i];
                var aimed = command.Command.Target;
                if (!TryValidate(context, world, command, rules, out var reason))
                {
                    // Beside a player the place shelters, attacking is a swing at nobody.
                    var atNobody = new PlayerCommand<Attack>(
                        command.Actor,
                        command.Sequence,
                        new Attack(EntityHandle.None)
                    );
                    aimed = EntityHandle.None;
                    if (
                        reason != CommandRejectionReason.SafeArea
                        || !TryValidate(context, world, atNobody, rules, out reason)
                    )
                    {
                        EmitRejection(context, command.Actor, command.Sequence, reason);
                        continue;
                    }
                }

                StartAttack(context, world, command.Actor, aimed, rules, ref random);
            }
        }

        foreach (var npc in world.Query<NpcState, Position>())
        {
            if (
                world.Components.TryGet<SummonState>(out _)
                && world.Has<SummonState>(npc)
                && !SummonRules.IsActive(world, npc, world.Read<SummonState>(npc), context.Tick.Tick.Value)
            )
            {
                continue;
            }

            var target = world.Read<NpcState>(npc).Target;
            if (
                !target.IsNone
                && TryValidate(
                    context,
                    world,
                    new PlayerCommand<Attack>(npc, NpcSequence, new Attack(target)),
                    rules,
                    out _
                )
            )
            {
                StartAttack(context, world, npc, target, rules, ref random);
            }
        }
    }

    /// <summary>Validates the actor, target, range, and cooldown of an attack request.</summary>
    private bool TryValidate(
        in SystemContext context,
        World world,
        in PlayerCommand<Attack> command,
        in CombatRules rules,
        out CommandRejectionReason reason
    )
    {
        reason = CommandRejectionReason.InvalidState;

        if (
            !world.Entities.IsAlive(command.Actor)
            || (!command.Command.Target.IsNone && !world.Entities.IsAlive(command.Command.Target))
        )
        {
            reason = CommandRejectionReason.UnknownTarget;
            return false;
        }

        if (
            !world.Has<Position>(command.Actor)
            || !world.Has<VitalPools>(command.Actor)
            || !world.Has<AttackState>(command.Actor)
        )
        {
            return false;
        }

        var attackerVitals = world.Read<VitalPools>(command.Actor);
        if (attackerVitals.IsDead)
        {
            return false;
        }

        if (StatusRules.HasRestriction(context.Content, world, command.Actor, StatusRestriction.CannotAttack))
        {
            reason = CommandRejectionReason.StatusPrevented;
            return false;
        }

        if (!command.Command.Target.IsNone)
        {
            if (
                StatusRules.HasRestriction(
                    context.Content,
                    world,
                    command.Command.Target,
                    StatusRestriction.Untargetable
                )
            )
            {
                reason = CommandRejectionReason.NotVisible;
                return false;
            }

            if (!world.Has<Position>(command.Command.Target) || !world.Has<VitalPools>(command.Command.Target))
            {
                reason = CommandRejectionReason.UnknownTarget;
                return false;
            }

            if (command.Actor == command.Command.Target || world.Read<VitalPools>(command.Command.Target).IsDead)
            {
                return false;
            }

            if (
                !FightRules.MayHurt(
                    context.Content,
                    world,
                    context.Tick,
                    command.Actor,
                    command.Command.Target,
                    _parties,
                    out var refusal
                )
            )
            {
                reason = refusal;
                return false;
            }

            var attackerPosition = world.Read<Position>(command.Actor);
            var targetPosition = world.Read<Position>(command.Command.Target);
            if (attackerPosition.Map != targetPosition.Map)
            {
                reason = CommandRejectionReason.NotVisible;
                return false;
            }

            var attack = AttackOf(context, world, command.Actor);
            if (
                !AttackGeometry.CanAim(
                    ShapeOf(context, attack),
                    attackerPosition,
                    targetPosition,
                    AttackGeometry.ReachUnits(rules, attack)
                )
            )
            {
                reason = CommandRejectionReason.OutOfRangeTarget;
                return false;
            }

            if (!AttackGeometry.HasLineOfSight(_collision!, attackerPosition, targetPosition))
            {
                reason = CommandRejectionReason.NotVisible;
                return false;
            }
        }

        var combat = world.Read<AttackState>(command.Actor);
        var cooldown = EffectiveCooldown(combat, rules);
        var tick = context.Tick.Tick.Value;

        if (combat.LastSwingTick != 0 && tick - combat.LastSwingTick < cooldown)
        {
            reason = CommandRejectionReason.OnCooldown;
            return false;
        }

        reason = CommandRejectionReason.InvalidState;
        return true;
    }

    /// <summary>
    /// Accepts an attack and starts its wind-up. A zero wind-up lands the blow in this same tick;
    /// otherwise the pending hit lands on the tick it was scheduled for.
    /// </summary>
    private void StartAttack(
        in SystemContext context,
        World world,
        EntityHandle attacker,
        EntityHandle aimed,
        in CombatRules rules,
        ref DeterministicRandom random
    )
    {
        var position = world.Read<Position>(attacker);
        if (!aimed.IsNone)
        {
            var aim = world.Read<Position>(aimed).World;
            var facing = AttackGeometry.FacingToward(position.World, aim);
            if (facing != Direction.None && facing != position.Facing)
            {
                position = position with { Facing = facing };
                using var face = world.Write<Position>(attacker);
                face.Value = position;
            }
        }

        var weapon = WeaponOf(context, world, attacker);
        var profile = AttackOf(context, world, attacker);
        var source = weapon?.Id.Value
            ?? (world.Has<NpcState>(attacker) ? world.Read<NpcState>(attacker).Definition.Value : Guid.Empty);
        var timing = AttackTiming.For(profile, rules);
        var tick = context.Tick.Tick.Value;
        var hitTick = timing.WindUpTicks > 0 ? tick + timing.WindUpTicks : 0;

        ImpactCues.On(context, world, profile?.SwingVisual, attacker, attacker, swing: true);
        context.Events?.Emit(new SwungEvent(attacker, context.Tick.Tick));

        // The component keeps the cycle of the swing just made, so changing weapons does not shorten it.
        var combat = world.Read<AttackState>(attacker);
        using (var write = world.Write<AttackState>(attacker))
        {
            write.Value = combat with
            {
                Target = aimed,
                LastSwingTick = tick,
                CooldownTicks = timing.CycleTicks,
                PendingHitTick = hitTick,
                PendingTarget = hitTick != 0 ? aimed : default,
                PendingSource = hitTick != 0 ? source : Guid.Empty,
            };
        }

        if (hitTick == 0)
        {
            Land(context, world, attacker, aimed, source, rules, ref random);
        }
    }

    /// <summary>Lands every wind-up whose scheduled tick has arrived, in ascending entity slot order.</summary>
    private void ResolvePendingHits(
        in SystemContext context,
        World world,
        in CombatRules rules,
        ref DeterministicRandom random
    )
    {
        var tick = context.Tick.Tick.Value;
        foreach (var attacker in world.Query<AttackState>())
        {
            var combat = world.Read<AttackState>(attacker);
            if (combat.PendingHitTick == 0 || tick < combat.PendingHitTick)
            {
                continue;
            }

            var aimed = combat.PendingTarget;
            var source = combat.PendingSource;
            using (var write = world.Write<AttackState>(attacker))
            {
                write.Value = write.Value with
                {
                    PendingHitTick = 0,
                    PendingTarget = default,
                    PendingSource = Guid.Empty,
                };
            }

            Land(context, world, attacker, aimed, source, rules, ref random);
        }
    }

    /// <summary>
    /// Resolves the blow of an attack at its hit tick. Positions, reach, shape, sight and who may hurt
    /// whom are all read again, so a target that dies, moves away, changes map or hides behind a wall
    /// during the wind-up is not hit.
    /// </summary>
    private void Land(
        in SystemContext context,
        World world,
        EntityHandle attacker,
        EntityHandle aimed,
        Guid source,
        in CombatRules rules,
        ref DeterministicRandom random
    )
    {
        if (
            !world.Entities.IsAlive(attacker)
            || !world.Has<Position>(attacker)
            || !world.Has<VitalPools>(attacker)
            || world.Read<VitalPools>(attacker).IsDead
            || StatusRules.HasRestriction(context.Content, world, attacker, StatusRestriction.CannotAttack)
        )
        {
            return;
        }

        var position = world.Read<Position>(attacker);
        var (weapon, profile) = ResolveAttackSource(context, source);
        var reach = AttackGeometry.ReachUnits(rules, profile);
        var shape = ShapeOf(context, profile);
        if (!aimed.IsNone && !StillValidAimed(context, world, attacker, aimed, position, shape, reach))
        {
            aimed = EntityHandle.None;
        }

        var atSomeone = !aimed.IsNone;
        if (profile is { Shape: WeaponShape.Projectile })
        {
            Shoot(world, attacker, aimed, source, profile, position, rules, context.Content.Maps);
        }
        else
        {
            Gather(context, world, attacker, aimed, position, shape, reach);
            var count = profile is { MaxTargets: > 0 } ? Math.Min(profile.MaxTargets, _struck.Count) : _struck.Count;
            atSomeone |= count > 0;
            for (var index = 0; index < count; index++)
            {
                Hit(context, world, attacker, _struck[index].Target, weapon, profile, rules, ref random);
            }
        }

        if (atSomeone)
        {
            var combat = world.Read<AttackState>(attacker);
            using var write = world.Write<AttackState>(attacker);
            write.Value = combat with { LastAttackTick = context.Tick.Tick.Value };
        }
    }

    private bool StillValidAimed(
        in SystemContext context,
        World world,
        EntityHandle attacker,
        EntityHandle aimed,
        in Position position,
        WeaponShape shape,
        int reach
    )
    {
        if (
            aimed.IsNone
            || !world.Entities.IsAlive(aimed)
            || !world.Has<Position>(aimed)
            || !world.Has<VitalPools>(aimed)
            || aimed == attacker
            || world.Read<VitalPools>(aimed).IsDead
            || StatusRules.HasRestriction(context.Content, world, aimed, StatusRestriction.Untargetable)
            || !FightRules.MayHurt(context.Content, world, context.Tick, attacker, aimed, _parties, out _)
        )
        {
            return false;
        }

        var target = world.Read<Position>(aimed);
        return target.Map == position.Map
            && AttackGeometry.InShape(shape, position, target.World, reach)
            && AttackGeometry.HasLineOfSight(_collision!, position, target);
    }

    private static (ItemDefinition? Weapon, WeaponProfile? Profile) ResolveAttackSource(
        in SystemContext context,
        Guid source
    )
    {
        if (source == Guid.Empty)
        {
            return (null, null);
        }

        if (context.Content.Definitions.Items.TryGet(new ContentId<ItemDefinition>(source), out var item))
        {
            return (item, item.Weapon);
        }

        return context.Content.Definitions.Npcs.TryGet(new ContentId<NpcDefinition>(source), out var npc)
            ? (null, npc.Weapon)
            : (null, null);
    }

    /// <summary>Lists who a swing hits, the aimed target first and then the nearest.</summary>
    private void Gather(
        in SystemContext context,
        World world,
        EntityHandle attacker,
        EntityHandle aimed,
        in Position position,
        WeaponShape shape,
        int reach
    )
    {
        _struck.Clear();
        if (shape == WeaponShape.Target)
        {
            if (!aimed.IsNone)
            {
                _struck.Add((-1, aimed));
            }

            return;
        }

        var attackerIsNpc = world.Has<NpcState>(attacker);
        foreach (var target in world.Query<Position, VitalPools>())
        {
            if (target == attacker || world.Read<VitalPools>(target).IsDead)
            {
                continue;
            }

            // The aimed target is hit whatever it is; a swing otherwise hurts only the other side.
            if (target == aimed)
            {
                _struck.Add((-1, target));
                continue;
            }

            var opponent = attackerIsNpc
                ? Factions.MayStrike(context.Content, world, attacker, target)
                : world.Has<NpcState>(target);
            var other = world.Read<Position>(target);
            if (
                !opponent
                || FightRules.IsUntouchable(context.Content, world, target)
                || !FightRules.MayHurt(context.Content, world, context.Tick, attacker, target, _parties, out _)
                || NpcSight.Apart(world, attacker, target)
                || other.Map != position.Map
                || !AttackGeometry.InShape(shape, position, other.World, reach)
                || StatusRules.HasRestriction(context.Content, world, target, StatusRestriction.Untargetable)
                || !AttackGeometry.HasLineOfSight(_collision!, position, other)
            )
            {
                continue;
            }

            long x = other.World.X - position.World.X;
            long y = other.World.Y - position.World.Y;
            _struck.Add(((x * x) + (y * y), target));
        }

        _struck.Sort(
            static (left, right) =>
                left.Distance != right.Distance
                    ? left.Distance.CompareTo(right.Distance)
                    : left.Target.Index.CompareTo(right.Target.Index)
        );
    }

    private static WeaponShape ShapeOf(in SystemContext context, WeaponProfile? profile) =>
        profile?.Shape ?? context.Content.Rules.Combat.AttackShape;

    /// <summary>Launches a weapon's shot at the aimed target, or the way the wielder faces.</summary>
    private static void Shoot(
        World world,
        EntityHandle attacker,
        EntityHandle aimed,
        Guid source,
        WeaponProfile profile,
        in Position position,
        in CombatRules rules,
        MapCatalog maps
    )
    {
        if (!world.Has<Casting>(attacker))
        {
            return;
        }

        var casting = world.Read<Casting>(attacker);
        var free = casting.FreeProjectile();
        if (free < 0)
        {
            return;
        }

        long x;
        long y;
        if (aimed.IsNone)
        {
            var delta = position.Facing.Delta();
            (x, y) = (delta.X, delta.Y);
        }
        else
        {
            var aim = world.Read<Position>(aimed).World;
            (x, y) = (aim.X - position.World.X, aim.Y - position.World.Y);
        }

        var speed = profile.ProjectileSpeed;
        var length = IntegerMath.Sqrt((x * x) + (y * y));
        var (velocityX, velocityY) = length == 0 ? (0, speed) : ((int)(x * speed / length), (int)(y * speed / length));
        using var write = world.Write<Casting>(attacker);
        write.Value = casting.WithProjectile(
            free,
            new Projectile(
                source,
                EntityHandle.None,
                position.World.X,
                position.World.Y,
                velocityX,
                velocityY,
                AttackGeometry.ReachUnits(rules, profile) + (2 * AttackGeometry.BodyRadius),
                1,
                (short)
                    Floors.OfShot(
                        maps,
                        position,
                        aimed.IsNone ? null : world.Read<Position>(aimed),
                        velocityX,
                        velocityY
                    ),
                EntityHandle.None,
                position.Map
            )
        );
    }

    private void MoveShots(in SystemContext context, World world, in CombatRules rules, ref DeterministicRandom random)
    {
        foreach (var shooter in world.Query<Casting, Position>())
        {
            for (var index = 0; index < Casting.ProjectileCapacity; index++)
            {
                var shot = world.Read<Casting>(shooter).Projectiles[index];
                if (shot.IsEmpty)
                {
                    continue;
                }

                ItemDefinition? weapon = null;
                WeaponProfile? profile;
                if (context.Content.Definitions.Items.TryGet(new ContentId<ItemDefinition>(shot.Source), out var item))
                {
                    (weapon, profile) = (item, item.Weapon);
                }
                else if (
                    context.Content.Definitions.Npcs.TryGet(new ContentId<NpcDefinition>(shot.Source), out var npc)
                )
                {
                    profile = npc.Weapon;
                }
                else
                {
                    continue;
                }

                var moved = Fly(context, world, shooter, shot, weapon, profile, rules, ref random);
                var casting = world.Read<Casting>(shooter);
                using var write = world.Write<Casting>(shooter);
                write.Value = casting.WithProjectile(index, moved);
            }
        }
    }

    /// <summary>Moves one shot for one tick; returns an empty one when it is spent.</summary>
    private Projectile Fly(
        in SystemContext context,
        World world,
        EntityHandle shooter,
        Projectile shot,
        ItemDefinition? weapon,
        WeaponProfile? profile,
        in CombatRules rules,
        ref DeterministicRandom random
    )
    {
        // Fight rules compare the two characters, so a shot ends when its shooter leaves the map.
        if (profile is null || world.Read<Position>(shooter).Map != shot.Map)
        {
            return default;
        }

        for (var travelled = 0; travelled < profile.ProjectileSpeed && shot.Remaining > 0; )
        {
            var length = Math.Min(ShotStep, Math.Min(profile.ProjectileSpeed - travelled, shot.Remaining));
            travelled += length;
            var next = new WorldPosition(
                shot.X + (shot.VelocityX * length / profile.ProjectileSpeed),
                shot.Y + (shot.VelocityY * length / profile.ProjectileSpeed)
            );
            // A shot from a bridge flies over the walls of the ground.
            if (
                shot.Floor == Floors.Ground
                    ? _collision!.IsBlocked(shot.Map, next.ToTile())
                    : !_collision!.IsInBounds(shot.Map, next.ToTile())
            )
            {
                ImpactCues.At(context, profile.ImpactVisual, shot.Map, new WorldPosition(shot.X, shot.Y), shooter);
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
                Hit(context, world, shooter, struck, weapon, profile, rules, ref random);

                // A shot loosed at nobody becomes an attack when it lands.
                if (world.Has<AttackState>(shooter))
                {
                    var state = world.Read<AttackState>(shooter);
                    using var write = world.Write<AttackState>(shooter);
                    write.Value = state with { LastAttackTick = context.Tick.Tick.Value };
                }

                return default;
            }
        }

        if (shot.Remaining > 0)
        {
            return shot;
        }

        ImpactCues.At(context, profile.ImpactVisual, shot.Map, new WorldPosition(shot.X, shot.Y), shooter);
        return default;
    }

    private EntityHandle FirstInTheWay(in SystemContext context, World world, EntityHandle shooter, Position shot)
    {
        var at = shot.World;
        var shooterIsNpc = world.Has<NpcState>(shooter);
        var found = EntityHandle.None;
        var closest = long.MaxValue;
        foreach (var target in world.Query<Position, VitalPools>())
        {
            if (
                target == shooter
                || world.Read<VitalPools>(target).IsDead
                || !(
                    shooterIsNpc
                        ? Factions.MayStrike(context.Content, world, shooter, target)
                        : world.Has<NpcState>(target) || world.Has<PlayerProfile>(target)
                )
            )
            {
                continue;
            }

            var position = world.Read<Position>(target);
            long x = position.World.X - at.X;
            long y = position.World.Y - at.Y;
            var distance = (x * x) + (y * y);
            const long Radius = ShotRadius;
            if (
                position.Map != shot.Map
                || !Floors.Meet(context.Content.Maps, shot, position)
                || distance > Radius * Radius
                || distance >= closest
                || StatusRules.HasRestriction(context.Content, world, target, StatusRestriction.Untargetable)
                || !FightRules.MayHurt(context.Content, world, context.Tick, shooter, target, _parties, out _)
            )
            {
                continue;
            }

            (found, closest) = (target, distance);
        }

        return found;
    }

    private static ItemDefinition? WeaponOf(in SystemContext context, World world, EntityHandle handle)
    {
        if (!world.Has<EquipmentState>(handle))
        {
            return null;
        }

        var weapon = world.Read<EquipmentState>(handle).Get(EquipmentSlot.Weapon);
        return !weapon.IsEmpty && context.Content.Definitions.Items.TryGet(weapon.Item, out var item) ? item : null;
    }

    // How an entity attacks: the weapon a player wears, or the way of the NPC's definition.
    private static WeaponProfile? AttackOf(in SystemContext context, World world, EntityHandle handle) =>
        world.Has<NpcState>(handle)
            ? context.Content.Definitions.Npcs.TryGet(world.Read<NpcState>(handle).Definition, out var npc)
                ? npc.Weapon
                : null
            : WeaponOf(context, world, handle)?.Weapon;

    /// <summary>The damage of the game's formula, or <see langword="null"/> when it has none.</summary>
    private long? FormulaDamage(
        in SystemContext context,
        World world,
        EntityHandle attacker,
        EntityHandle target,
        in CombatRules rules,
        ref DeterministicRandom random
    )
    {
        if (rules.DamageFormula is { } text)
        {
            if (!string.Equals(text, _formulaText, StringComparison.Ordinal))
            {
                _formulaText = text;
                _ = Formula.TryParse(text, out _formula, out _);
            }

            if (_formula is { } formula)
            {
                var baseDamage = rules.BaseDamage;
                var attackerKey = world.Entities.Key(attacker);
                var variables = _variables;
                return SimulationFormulaContext
                    .Evaluate(
                        formula,
                        world,
                        context.Content,
                        attacker,
                        target,
                        ref random,
                        parties: _parties,
                        extraResolver: (name, out value) =>
                        {
                            if (name.Equals("base", StringComparison.Ordinal))
                            {
                                value = baseDamage;
                                return true;
                            }

                            if (variables is not null)
                            {
                                if (name.StartsWith("var.", StringComparison.Ordinal))
                                {
                                    value = variables.GetCharacterNumber(attackerKey, name["var.".Length..].ToString());
                                    return true;
                                }

                                if (name.StartsWith("world.", StringComparison.Ordinal))
                                {
                                    value = variables.GetWorldNumber(name["world.".Length..].ToString());
                                    return true;
                                }
                            }

                            value = 0L;
                            return false;
                        }
                    )
                    .Value;
            }
        }

        return null;
    }

    private void Hit(
        in SystemContext context,
        World world,
        EntityHandle attacker,
        EntityHandle target,
        ItemDefinition? weapon,
        WeaponProfile? attack,
        in CombatRules rules,
        ref DeterministicRandom random
    )
    {
        var damageType = weapon?.DamageType;
        var formula = FormulaDamage(context, world, attacker, target, rules, ref random);
        var input = DamageResolver.CreateInput(
            context.Content,
            world,
            attacker,
            target,
            (int)Math.Clamp(formula ?? rules.BaseDamage, 0, int.MaxValue),
            damageType,
            periodic: false
        );
        if (formula is null)
        {
            var magical = input.Category == DamageCategory.Magical;
            input = input with
            {
                UsePrecomputedBase = false,
                AttackStat = StatOf(context, world, attacker, magical ? CombatStat.Intelligence : CombatStat.Strength),
                DefenseStat = StatOf(context, world, target, magical ? CombatStat.Will : CombatStat.Endurance),
            };
        }

        var resolved = DamageResolver.Resolve(in input, in rules, ref random);
        if (attack is { DamagePercent: not 100 } profile && resolved.FinalDamage > 0)
        {
            var share = Math.Clamp(resolved.FinalDamage * (long)profile.DamagePercent / 100, 1, int.MaxValue);
            resolved = resolved with { FinalDamage = (int)share };
        }

        DamageResolver.ApplyToTarget(world, target, in resolved);

        var commands = context.Commands;
        Action<Requests.EffectRequest>? enqueue = commands is not null ? req => commands.Add(req) : null;
        StatusRules.ClearByTrigger(
            context.Content,
            world,
            context.Tick.Tick,
            attacker,
            StatusEndTrigger.Attack,
            enqueue,
            context.Events
        );

        var landed = resolved.Outcome is not (HitOutcome.Miss or HitOutcome.Dodge);
        if (landed && resolved.FinalDamage > 0)
        {
            StatusRules.ClearByTrigger(
                context.Content,
                world,
                context.Tick.Tick,
                target,
                StatusEndTrigger.Damage,
                enqueue,
                context.Events
            );
        }

        if (landed)
        {
            StatusRules.EnqueueCombatHookEffects(
                context.Content,
                world,
                attacker,
                target,
                onHit: true,
                context.Commands
            );
            StatusRules.EnqueueCombatHookEffects(
                context.Content,
                world,
                target,
                attacker,
                onHit: false,
                context.Commands
            );
        }

        FightRules.RecordHit(context.Content, world, context.Tick, attacker, target);
        if (landed)
        {
            ImpactCues.On(
                context,
                world,
                attack?.ImpactVisual,
                target,
                attacker,
                onBlow: attack is not { Shape: WeaponShape.Projectile }
            );
        }

        var credit = FightRules.Credit(world, attacker);
        DamageResolver.Emit(
            context.Events,
            attacker,
            target,
            context.Tick.Tick,
            in resolved,
            attack is { Shape: WeaponShape.Projectile } ? DamageSource.Shot : DamageSource.Swing,
            credit == attacker ? null : credit
        );
    }

    private enum CombatStat
    {
        Strength,
        Intelligence,
        Endurance,
        Will,
    }

    /// <summary>Resolves an entity's effective attribute from its class, progression, equipment, or NPC definition.</summary>
    private static int StatOf(in SystemContext context, World world, EntityHandle handle, CombatStat stat)
    {
        if (TryEffectiveAttributes(context, world, handle, out var attributes))
        {
            return Pick(attributes, stat);
        }

        if (world.Has<ProgressionState>(handle))
        {
            var progression = world.Read<ProgressionState>(handle);
            return stat switch
            {
                CombatStat.Strength => progression.Strength,
                CombatStat.Intelligence => progression.Intelligence,
                CombatStat.Endurance => progression.Endurance,
                _ => progression.Will,
            };
        }

        return
            world.Has<NpcState>(handle)
            && context.Content.Definitions.Npcs.TryGet(world.Read<NpcState>(handle).Definition, out var definition)
            ? Pick(definition.Stats, stat)
            : 0;
    }

    private static int Pick(in StatBlock stats, CombatStat stat) =>
        stat switch
        {
            CombatStat.Strength => stats.Strength,
            CombatStat.Intelligence => stats.Intelligence,
            CombatStat.Endurance => stats.Endurance,
            _ => stats.Will,
        };

    /// <summary>
    /// Resolves the single class-plus-allocated-plus-equipment derivation for a player entity.
    /// </summary>
    /// <param name="context">The tick context that pins the content snapshot.</param>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity whose effective attributes are resolved.</param>
    /// <param name="attributes">The derived attributes when the entity is a player with a resolvable class.</param>
    /// <returns>
    /// <see langword="true"/> when the entity has a profile, progression, and resolvable class;
    /// <see langword="false"/> for an NPC or a dangling class, so the caller keeps the existing fallback.
    /// </returns>
    private static bool TryEffectiveAttributes(
        in SystemContext context,
        World world,
        EntityHandle handle,
        out StatBlock attributes
    ) => DamageResolver.TryEffectiveAttributes(context.Content, world, handle, out attributes);

    /// <summary>Uses the component cycle when a spawner set one, otherwise the rule default.</summary>
    private static int EffectiveCooldown(in AttackState combat, in CombatRules rules) =>
        combat.CooldownTicks > 0 ? combat.CooldownTicks : rules.AttackCycleTicks;

    /// <summary>Emits a rejection fact when the zone has an event buffer.</summary>
    private static void EmitRejection(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    )
    {
        var events = context.Events;
        if (events is null)
        {
            return;
        }

        events.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
    }
}
