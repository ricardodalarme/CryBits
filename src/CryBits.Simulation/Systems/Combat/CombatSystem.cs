using CryBits.Content.Formulas;
using CryBits.Simulation.Formulas;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Simulation.Ecs;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Statuses;
using CryBits.Simulation.Variables;
using CombatComponent = CryBits.Contracts.Components.Combat;
using ProgressionComponent = CryBits.Contracts.Components.Progression;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Combat;

/// <summary>
/// The authoritative melee combat system of a zone.
/// </summary>
/// <remarks>
/// <para>
/// The system resolves <see cref="AttackCommand"/> requests with the integer tunables of
/// <see cref="CryBits.Content.Rules.CombatRules"/> and a named <see cref="RandomStream.Combat"/> draw.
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
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(Position),
        typeof(VitalsComponent),
        typeof(CombatComponent),
        typeof(ProgressionComponent),
        typeof(NpcState),
        typeof(PlayerProfile),
        typeof(EquipmentState),
        typeof(DialogueSession),
        typeof(ShopSession),
        typeof(ActiveStatuses),
    ],
    Writes = [typeof(VitalsComponent), typeof(CombatComponent), typeof(Position), typeof(ActiveStatuses)],
    After = [typeof(Movement.MovementSystem)],
    Cadence = 1)]
public sealed class CombatSystem : ISystem
{
    /// <summary>The parts-per-thousand denominator used by the combat rules.</summary>
    public const int PerMille = 1000;

    /// <summary>
    /// The per-mille scale applied to the attacker's strength.
    /// </summary>
    /// <remarks>
    /// <see cref="CryBits.Content.Rules.CombatRules"/> does not carry a strength scale yet, so the
    /// package fixes the neutral scale of 1000: one point of strength adds one point of raw damage.
    /// W4-H extends the rules when equipment modifiers join the damage formula.
    /// </remarks>
    public const int StrengthScalePerMille = 1000;

    // NPC swings are not client commands; any non-zero sequence satisfies the command contract.
    private const uint NpcSequence = 1;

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

        // One generator per tick: every hit consumes the next draw of the tick's Combat stream in
        // command order. Deriving it inside the loop would replay the first draw.
        var random = context.Random.For(context.Tick.Tick, RandomStream.Combat);

        if (context.Commands is { } commands)
        {
            var pending = commands.Get<AttackCommand>();
            for (var i = 0; i < pending.Length; i++)
            {
                var command = pending[i];
                if (!TryValidate(context, world, command, rules, out var reason))
                {
                    EmitRejection(context, command.Actor, command.Sequence, reason);
                    continue;
                }

                Swing(context, world, command.Actor, command.Target, rules, ref random);
            }
        }

        foreach (var npc in world.Query<NpcState, Position>())
        {
            var target = world.Read<NpcState>(npc).Target;
            if (!target.IsNone
                && context.Content.Definitions.Npcs.TryGet(world.Read<NpcState>(npc).Definition, out var definition)
                && definition.Behavior == NpcBehavior.Aggressive
                && TryValidate(context, world, new AttackCommand(npc, NpcSequence, target), rules, out _))
            {
                Swing(context, world, npc, target, rules, ref random);
            }
        }
    }

    /// <summary>Validates the actor, target, range, and cooldown of an attack request.</summary>
    private bool TryValidate(
        in SystemContext context,
        World world,
        in AttackCommand command,
        in CryBits.Content.Rules.CombatRules rules,
        out CommandRejectionReason reason)
    {
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(command.Actor)
            || (!command.Target.IsNone && !world.Entities.IsAlive(command.Target)))
        {
            reason = CommandRejectionReason.UnknownTarget;
            return false;
        }

        if (!world.Has<Position>(command.Actor)
            || !world.Has<VitalsComponent>(command.Actor)
            || !world.Has<CombatComponent>(command.Actor))
        {
            return false;
        }

        var attackerVitals = world.Read<VitalsComponent>(command.Actor);
        if (attackerVitals.IsDead)
        {
            return false;
        }

        if (StatusRules.HasRestriction(context.Content, world, command.Actor, StatusRestriction.CannotAttack))
        {
            reason = CommandRejectionReason.StatusPrevented;
            return false;
        }

        if (!command.Target.IsNone)
        {
            if (StatusRules.HasRestriction(context.Content, world, command.Target, StatusRestriction.Untargetable))
            {
                reason = CommandRejectionReason.NotVisible;
                return false;
            }
            if (!world.Has<Position>(command.Target) || !world.Has<VitalsComponent>(command.Target))
            {
                reason = CommandRejectionReason.UnknownTarget;
                return false;
            }

            if (command.Actor == command.Target || world.Read<VitalsComponent>(command.Target).IsDead)
            {
                return false;
            }

            if (!FightRules.MayHurt(
                context.Content, world, context.Tick, command.Actor, command.Target, _parties, out var refusal))
            {
                reason = refusal;
                return false;
            }

            var attackerPosition = world.Read<Position>(command.Actor);
            var targetPosition = world.Read<Position>(command.Target);
            if (attackerPosition.Map != targetPosition.Map)
            {
                reason = CommandRejectionReason.NotVisible;
                return false;
            }

            if (!AttackGeometry.InReach(attackerPosition.World, targetPosition.World, Reach(rules)))
            {
                reason = CommandRejectionReason.OutOfRangeTarget;
                return false;
            }

            if (!AttackGeometry.HasLineOfSight(
                _collision!, attackerPosition.Map, attackerPosition.World, targetPosition.World))
            {
                reason = CommandRejectionReason.NotVisible;
                return false;
            }
        }

        var combat = world.Read<CombatComponent>(command.Actor);
        var cooldown = EffectiveCooldown(combat, rules);
        var tick = context.Tick.Tick.Value;

        if (combat.LastAttackTick != 0 && tick - combat.LastAttackTick < cooldown)
        {
            reason = CommandRejectionReason.OnCooldown;
            return false;
        }

        reason = CommandRejectionReason.InvalidState;
        return true;
    }

    private void Swing(
        in SystemContext context,
        World world,
        CryBits.Core.Ids.EntityHandle attacker,
        CryBits.Core.Ids.EntityHandle aimed,
        in CryBits.Content.Rules.CombatRules rules,
        ref DeterministicRandom random)
    {
        var position = world.Read<Position>(attacker);
        if (!aimed.IsNone)
        {
            var aim = world.Read<Position>(aimed).World;
            var facing = Heading.FromVector(aim.X - position.World.X, aim.Y - position.World.Y).Facing;
            if (facing != Direction.None && facing != position.Facing)
            {
                position = position with { Facing = facing };
                using var write = world.Write<Position>(attacker);
                write.Value = position;
            }
        }

        var attackerIsNpc = world.Has<NpcState>(attacker);
        foreach (var target in world.Query<Position, VitalsComponent>())
        {
            if (target == attacker || world.Read<VitalsComponent>(target).IsDead)
            {
                continue;
            }

            // A swing hurts the other side; the aimed target is hit whatever it is.
            if (target != aimed)
            {
                var opponent = attackerIsNpc ? world.Has<PlayerProfile>(target) : world.Has<NpcState>(target);
                var other = world.Read<Position>(target);
                if (!opponent
                    || other.Map != position.Map
                    || !AttackGeometry.InArc(position.World, position.Facing, other.World, Reach(rules))
                    || !AttackGeometry.HasLineOfSight(_collision!, position.Map, position.World, other.World))
                {
                    continue;
                }
            }

            Hit(context, world, attacker, target, rules, ref random);
        }

        var combat = world.Read<CombatComponent>(attacker);
        using var cooldown = world.Write<CombatComponent>(attacker);
        cooldown.Value = combat with
        {
            Target = aimed,
            LastAttackTick = context.Tick.Tick.Value,
            CooldownTicks = EffectiveCooldown(combat, rules),
        };
    }

    private static int Reach(in CryBits.Content.Rules.CombatRules rules) =>
        (int)Math.Min(rules.AttackRangeTiles * (long)WorldUnits.PerTile, 64L * WorldUnits.PerTile);

    private long Mitigated(
        in SystemContext context,
        World world,
        CryBits.Core.Ids.EntityHandle attacker,
        CryBits.Core.Ids.EntityHandle target,
        in CryBits.Content.Rules.CombatRules rules,
        ref DeterministicRandom random)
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
                return SimulationFormulaContext.Evaluate(
                    formula, world, context.Content, attacker, target, ref random,
                    parties: _parties,
                    extraResolver: (ReadOnlySpan<char> name, out long value) =>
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
                    }).Value;
            }
        }

        var strength = StrengthOf(context, world, attacker);
        var endurance = EnduranceOf(context, world, target);
        return rules.BaseDamage
            + ((long)strength * StrengthScalePerMille / PerMille)
            - ((long)endurance * rules.DefenseScale / PerMille);
    }

    private void Hit(
        in SystemContext context,
        World world,
        CryBits.Core.Ids.EntityHandle attacker,
        CryBits.Core.Ids.EntityHandle target,
        in CryBits.Content.Rules.CombatRules rules,
        ref DeterministicRandom random)
    {
        // A huge formula result must not overflow the critical multiplication below.
        var mitigated = Math.Min(Mitigated(context, world, attacker, target, rules, ref random), int.MaxValue);
        if (mitigated < 1)
        {
            mitigated = 1;
        }

        var critical = random.NextBool(rules.CriticalChancePerMille, PerMille);
        var damage = critical
            ? mitigated * rules.CriticalMultiplierPerMille / PerMille
            : mitigated;

        if (damage > int.MaxValue)
        {
            damage = int.MaxValue;
        }

        var damageType = DamageTypeOf(context, world, attacker);
        var resistance = ResistanceOf(context, world, target, damageType);
        DamageMath.Apply((int)damage, resistance, out var damageAfter, out var healing);
        damage = FightRules.ScaleDamage(context.Content.Rules.FairPlay, world, attacker, target, damageAfter);

        if (StatusRules.HasRestriction(context.Content, world, target, StatusRestriction.Invulnerable))
        {
            damage = 0;
        }
        else if (damage > 0)
        {
            damage = StatusRules.AbsorbDamageWithShields(world, target, (int)damage);
        }

        var vitals = world.Read<VitalsComponent>(target);
        var hitPoints = (long)vitals.Hp - damage + healing;
        if (hitPoints < 0)
        {
            hitPoints = 0;
        }

        if (hitPoints > vitals.MaxHp)
        {
            hitPoints = vitals.MaxHp;
        }

        var updated = vitals with { Hp = (int)hitPoints };
        using (var write = world.Write<VitalsComponent>(target))
        {
            write.Value = updated;
        }

        var commands = context.Commands;
        Action<Effects.EffectRequest>? enqueue = commands is not null ? req => commands.Add(req) : null;
        StatusRules.ClearByTrigger(context.Content, world, context.Tick.Tick, attacker, StatusEndTrigger.Attack, enqueue, context.Events);
        if (damage > 0)
        {
            StatusRules.ClearByTrigger(context.Content, world, context.Tick.Tick, target, StatusEndTrigger.Damage, enqueue, context.Events);
        }

        StatusRules.EnqueueCombatHookEffects(context.Content, world, attacker, target, onHit: true, context.Commands);
        StatusRules.EnqueueCombatHookEffects(context.Content, world, target, attacker, onHit: false, context.Commands);

        FightRules.RecordHit(context.Content, world, context.Tick, attacker, target);

        var events = context.Events;
        if (events is not null)
        {
            events.Emit(
                new DamageDealtEvent(
                    attacker,
                    target,
                    (int)damage,
                    critical,
                    context.Tick.Tick));
        }
    }

    private static ContentId<DamageTypeDefinition>? DamageTypeOf(
        in SystemContext context,
        World world,
        CryBits.Core.Ids.EntityHandle attacker)
    {
        if (!world.Has<EquipmentState>(attacker))
        {
            return null;
        }

        var weapon = world.Read<EquipmentState>(attacker).Get(EquipmentSlot.Weapon);
        return !weapon.IsEmpty
            && context.Content.Definitions.Items.TryGet(weapon.Item, out var item)
            ? item.DamageType
            : null;
    }

    private static int ResistanceOf(
        in SystemContext context,
        World world,
        CryBits.Core.Ids.EntityHandle target,
        ContentId<DamageTypeDefinition>? type)
    {
        if (type is null)
        {
            return DamageMath.NeutralPerMille;
        }

        if (world.Has<NpcState>(target)
            && context.Content.Definitions.Npcs.TryGet(world.Read<NpcState>(target).Definition, out var npc))
        {
            return DamageMath.ResistanceOf(npc.Resistances, type);
        }

        if (world.Has<PlayerProfile>(target)
            && context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(target).Class, out var playerClass))
        {
            var resistance = DamageMath.ResistanceOf(playerClass.Resistances, type);
            if (world.Has<EquipmentState>(target))
            {
                var equipment = world.Read<EquipmentState>(target);
                for (var index = 0; index < EquipmentState.Capacity; index++)
                {
                    var stack = equipment.Get(index);
                    if (stack.IsEmpty
                        || !context.Content.Definitions.Items.TryGet(stack.Item, out var item))
                    {
                        continue;
                    }

                    var itemResistance = DamageMath.ResistanceOf(item.Resistances, type);
                    if (itemResistance != DamageMath.NeutralPerMille)
                    {
                        resistance = Math.Clamp(
                            resistance + itemResistance,
                            DamageResistance.MinPerMille,
                            DamageResistance.MaxPerMille);
                    }
                }
            }

            return resistance;
        }

        return DamageMath.NeutralPerMille;
    }

    /// <summary>Resolves an entity's effective strength from its class, progression, equipment, or NPC definition.</summary>
    private static int StrengthOf(in SystemContext context, World world, CryBits.Core.Ids.EntityHandle handle)
    {
        if (TryEffectiveAttributes(context, world, handle, out var attributes))
        {
            return attributes.Strength;
        }

        if (world.Has<ProgressionComponent>(handle))
        {
            return world.Read<ProgressionComponent>(handle).Strength;
        }

        if (world.Has<NpcState>(handle))
        {
            var npc = world.Read<NpcState>(handle);
            if (context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition))
            {
                return definition.Stats.Strength;
            }
        }

        return 0;
    }

    /// <summary>Resolves an entity's effective endurance from its class, progression, equipment, or NPC definition.</summary>
    private static int EnduranceOf(in SystemContext context, World world, CryBits.Core.Ids.EntityHandle handle)
    {
        if (TryEffectiveAttributes(context, world, handle, out var attributes))
        {
            return attributes.Endurance;
        }

        if (world.Has<ProgressionComponent>(handle))
        {
            return world.Read<ProgressionComponent>(handle).Endurance;
        }

        if (world.Has<NpcState>(handle))
        {
            var npc = world.Read<NpcState>(handle);
            if (context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition))
            {
                return definition.Stats.Endurance;
            }
        }

        return 0;
    }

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
        CryBits.Core.Ids.EntityHandle handle,
        out StatBlock attributes)
    {
        attributes = default;

        if (!world.Has<PlayerProfile>(handle) || !world.Has<ProgressionComponent>(handle))
        {
            return false;
        }

        var progression = world.Read<ProgressionComponent>(handle);
        var profile = world.Read<PlayerProfile>(handle);
        var equipment = world.Has<EquipmentState>(handle)
            ? world.Read<EquipmentState>(handle)
            : EquipmentState.Empty;

        List<StatChange>? statusChanges = null;
        if (StatusRules.HasComponent(world, handle))
        {
            var statuses = world.Read<ActiveStatuses>(handle);
            if (!statuses.IsEmpty)
            {
                statusChanges = [];
                StatusRules.AddStatusChanges(statusChanges, context.Content, in statuses);
            }
        }

        return DerivedVitals.TryResolveAttributes(context.Content, profile, progression, equipment, out attributes, statusChanges);
    }

    /// <summary>Uses the component cooldown when a spawner set one, otherwise the rule default.</summary>
    private static int EffectiveCooldown(in CombatComponent combat, in CryBits.Content.Rules.CombatRules rules) =>
        combat.CooldownTicks > 0 ? combat.CooldownTicks : rules.AttackCooldownTicks;

    /// <summary>Emits a rejection fact when the zone has an event buffer.</summary>
    private static void EmitRejection(
        in SystemContext context,
        CryBits.Core.Ids.EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason)
    {
        var events = context.Events;
        if (events is null)
        {
            return;
        }

        events.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
    }
}
