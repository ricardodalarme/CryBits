using CryBits.Content.Definitions;
using CryBits.Core.Determinism;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Common;
using CombatComponent = CryBits.Simulation.Contracts.Components.Combat;
using ProgressionComponent = CryBits.Simulation.Contracts.Components.Progression;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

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
    ],
    Writes = [typeof(VitalsComponent), typeof(CombatComponent)],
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

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        var world = context.World;
        var rules = context.Content.Rules.Combat;
        var pending = commands.Get<AttackCommand>();

        // One generator per tick: every accepted attack consumes the next draw of the tick's
        // Combat stream in command order. Deriving it inside the loop would replay the first draw.
        var random = context.Random.For(context.Tick.Tick, RandomStream.Combat);

        for (var i = 0; i < pending.Length; i++)
        {
            var command = pending[i];

            if (!TryValidate(context, world, command, rules, out var reason))
            {
                EmitRejection(context, command.Actor, command.Sequence, reason);
                continue;
            }

            Resolve(context, world, command, rules, ref random);
        }
    }

    /// <summary>Validates the actor, target, range, and cooldown of an attack request.</summary>
    private static bool TryValidate(
        in SystemContext context,
        World world,
        in AttackCommand command,
        in CryBits.Content.Rules.CombatRules rules,
        out CommandRejectionReason reason)
    {
        reason = CommandRejectionReason.InvalidState;

        if (!world.Entities.IsAlive(command.Actor) || !world.Entities.IsAlive(command.Target))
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

        if (!world.Has<Position>(command.Target) || !world.Has<VitalsComponent>(command.Target))
        {
            reason = CommandRejectionReason.UnknownTarget;
            return false;
        }

        if (command.Actor == command.Target)
        {
            return false;
        }

        var attackerVitals = world.Read<VitalsComponent>(command.Actor);
        if (attackerVitals.IsDead)
        {
            return false;
        }

        var targetVitals = world.Read<VitalsComponent>(command.Target);
        if (targetVitals.IsDead)
        {
            return false;
        }

        var attackerPosition = world.Read<Position>(command.Actor);
        var targetPosition = world.Read<Position>(command.Target);

        if (attackerPosition.Map != targetPosition.Map)
        {
            reason = CommandRejectionReason.NotVisible;
            return false;
        }

        var distance = ChebyshevDistance(attackerPosition.Tile, targetPosition.Tile);
        if (distance > rules.AttackRangeTiles)
        {
            reason = CommandRejectionReason.OutOfRangeTarget;
            return false;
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

    /// <summary>Applies one validated attack: damage, cooldown, and the damage fact.</summary>
    private static void Resolve(
        in SystemContext context,
        World world,
        in AttackCommand command,
        in CryBits.Content.Rules.CombatRules rules,
        ref DeterministicRandom random)
    {
        var strength = StrengthOf(context, world, command.Actor);
        var endurance = EnduranceOf(context, world, command.Target);

        var raw = (long)rules.BaseDamage
            + ((long)strength * StrengthScalePerMille / PerMille);
        var mitigation = (long)endurance * rules.DefenseScale / PerMille;
        var mitigated = raw - mitigation;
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

        var vitals = world.Read<VitalsComponent>(command.Target);
        var hitPoints = (long)vitals.Hp - damage;
        if (hitPoints < 0)
        {
            hitPoints = 0;
        }

        if (hitPoints > vitals.MaxHp)
        {
            hitPoints = vitals.MaxHp;
        }

        var updated = vitals with { Hp = (int)hitPoints };
        using (var write = world.Write<VitalsComponent>(command.Target))
        {
            write.Value = updated;
        }

        var combat = world.Read<CombatComponent>(command.Actor);
        var cooldown = EffectiveCooldown(combat, rules);
        using (var write = world.Write<CombatComponent>(command.Actor))
        {
            write.Value = combat with
            {
                Target = command.Target,
                LastAttackTick = context.Tick.Tick.Value,
                CooldownTicks = cooldown,
            };
        }

        var events = context.Events;
        if (events is not null)
        {
            events.Emit(
                new DamageDealtEvent(
                    command.Actor,
                    command.Target,
                    (int)damage,
                    critical,
                    context.Tick.Tick));
        }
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

        return DerivedVitals.TryResolveAttributes(context.Content, profile, progression, equipment, out attributes);
    }

    /// <summary>Uses the component cooldown when a spawner set one, otherwise the rule default.</summary>
    private static int EffectiveCooldown(in CombatComponent combat, in CryBits.Content.Rules.CombatRules rules) =>
        combat.CooldownTicks > 0 ? combat.CooldownTicks : rules.AttackCooldownTicks;

    /// <summary>Computes the Chebyshev tile distance without overflowing.</summary>
    private static long ChebyshevDistance(TilePosition left, TilePosition right)
    {
        var dx = Math.Abs((long)left.X - right.X);
        var dy = Math.Abs((long)left.Y - right.Y);
        return Math.Max(dx, dy);
    }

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
