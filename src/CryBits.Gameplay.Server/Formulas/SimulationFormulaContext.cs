using CryBits.Content.Catalogs;
using CryBits.Content.Formulas;
using CryBits.Contracts.Movement;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Formulas;

/// <summary>
/// Evaluates <see cref="Formula"/> expressions against live simulation entities with deterministic
/// seeded randomness and zero floating-point arithmetic.
/// </summary>
public static class SimulationFormulaContext
{
    /// <summary>
    /// Evaluates a compiled formula for an actor and optional target in the simulation world.
    /// </summary>
    /// <param name="formula">The compiled formula to evaluate.</param>
    /// <param name="world">The simulation world.</param>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="actor">The acting entity (user / caster / attacker).</param>
    /// <param name="target">The target entity, or <see cref="EntityHandle.None"/> when self-only.</param>
    /// <param name="parties">Optional party registry for <c>party.size</c>.</param>
    /// <param name="random">Optional seeded random stream for <c>random(min, max)</c>.</param>
    /// <param name="extraResolver">Optional fallback resolver (e.g. for character/world variables).</param>
    /// <param name="tick">Optional simulation tick context for <c>tick</c> and <c>hertz</c>.</param>
    /// <param name="day">Optional game day provider for <c>day</c>.</param>
    /// <returns>The integer evaluation result and division-by-zero flag.</returns>
    public static FormulaEvaluation Evaluate(
        Formula formula,
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        EntityHandle target = default,
        IPartyQuery? parties = null,
        DeterministicRandom? random = null,
        FormulaValueResolver? extraResolver = null,
        TickContext? tick = null,
        IGameDay? day = null
    )
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(content);

        var rng = random;
        FormulaRandomProvider? rngProvider = rng.HasValue
            ? (min, max) =>
            {
                var r = rng.Value;
                var value = NextInRange(ref r, min, max);
                rng = r;
                return value;
            }
            : null;

        var context = new FormulaContext(
            (name, out value) =>
                TryResolve(world, content, actor, target, parties, extraResolver, tick, day, name, out value),
            rngProvider
        );

        return formula.Evaluate(in context);
    }

    /// <summary>
    /// Evaluates a formula with a mutable <see cref="DeterministicRandom"/> reference so the caller's
    /// RNG state advances deterministically.
    /// </summary>
    public static FormulaEvaluation Evaluate(
        Formula formula,
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        EntityHandle target,
        ref DeterministicRandom random,
        IPartyQuery? parties = null,
        FormulaValueResolver? extraResolver = null,
        TickContext? tick = null,
        IGameDay? day = null
    )
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(content);

        var rng = random;
        var context = new FormulaContext(
            (name, out value) =>
                TryResolve(world, content, actor, target, parties, extraResolver, tick, day, name, out value),
            (min, max) =>
            {
                var value = NextInRange(ref rng, min, max);
                return value;
            }
        );

        var result = formula.Evaluate(in context);
        random = rng;
        return result;
    }

    private static bool TryResolve(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        EntityHandle target,
        IPartyQuery? parties,
        FormulaValueResolver? extraResolver,
        TickContext? tick,
        IGameDay? day,
        ReadOnlySpan<char> name,
        out long value
    )
    {
        if (name.StartsWith("target.", StringComparison.Ordinal))
        {
            return TryResolveEntity(world, content, target, name["target.".Length..], out value);
        }

        if (name.Equals("party.size", StringComparison.Ordinal))
        {
            value = ResolvePartySize(world, actor, parties);
            return true;
        }

        if (name.Equals("map.monsters", StringComparison.Ordinal))
        {
            value = CountMapMonsters(world, content, actor);
            return true;
        }

        if (name.Equals("day", StringComparison.Ordinal))
        {
            value = Math.Max(1, day?.Today ?? 1);
            return true;
        }

        if (name.Equals("tick", StringComparison.Ordinal))
        {
            value = tick is { } current ? (long)current.WorldTick : 0L;
            return true;
        }

        if (name.Equals("hertz", StringComparison.Ordinal))
        {
            value = tick is { } current ? Math.Max(1, current.Rate.Hertz) : 30L;
            return true;
        }

        if (TryResolveEntity(world, content, actor, name, out value))
        {
            return true;
        }

        if (extraResolver is not null && extraResolver(name, out value))
        {
            return true;
        }

        value = 0L;
        return false;
    }

    private static bool TryResolveEntity(
        World world,
        ContentSnapshot content,
        EntityHandle entity,
        ReadOnlySpan<char> field,
        out long value
    )
    {
        value = 0L;
        if (entity.IsNone || !world.Entities.IsAlive(entity))
        {
            return false;
        }

        var credited = FightRules.Credit(world, entity);
        if (field.Equals("level", StringComparison.Ordinal))
        {
            if (world.Has<ProgressionState>(credited))
            {
                value = world.Read<ProgressionState>(credited).Level;
                return true;
            }

            return false;
        }

        if (world.Has<VitalPools>(entity))
        {
            var vitals = world.Read<VitalPools>(entity);
            if (field.Equals("hp", StringComparison.Ordinal))
            {
                value = vitals.Hp;
                return true;
            }

            if (field.Equals("max_hp", StringComparison.Ordinal))
            {
                value = vitals.MaxHp;
                return true;
            }

            if (field.Equals("mp", StringComparison.Ordinal))
            {
                value = vitals.Mp;
                return true;
            }

            if (field.Equals("max_mp", StringComparison.Ordinal))
            {
                value = vitals.MaxMp;
                return true;
            }
        }

        if (world.Has<PlayerProfile>(credited) && world.Has<ProgressionState>(credited))
        {
            var profile = world.Read<PlayerProfile>(credited);
            var progression = world.Read<ProgressionState>(credited);
            var equipment = world.Has<EquipmentState>(credited) ? world.Read<EquipmentState>(credited) : default;
            if (DerivedVitals.TryResolveAttributes(content, in profile, in progression, in equipment, out var attrs))
            {
                if (
                    field.Equals("strength", StringComparison.Ordinal)
                    || field.Equals("attack", StringComparison.Ordinal)
                )
                {
                    value = attrs.Strength;
                    return true;
                }

                if (
                    field.Equals("endurance", StringComparison.Ordinal)
                    || field.Equals("defense", StringComparison.Ordinal)
                )
                {
                    value = attrs.Endurance;
                    return true;
                }

                if (field.Equals("intelligence", StringComparison.Ordinal))
                {
                    value = attrs.Intelligence;
                    return true;
                }

                if (field.Equals("agility", StringComparison.Ordinal))
                {
                    value = attrs.Agility;
                    return true;
                }

                if (field.Equals("will", StringComparison.Ordinal))
                {
                    value = attrs.Will;
                    return true;
                }
            }
        }
        else if (
            world.Has<NpcState>(credited)
            && content.Definitions.Npcs.TryGet(world.Read<NpcState>(credited).Definition, out var npc)
        )
        {
            var stats = npc.Stats;
            if (field.Equals("strength", StringComparison.Ordinal) || field.Equals("attack", StringComparison.Ordinal))
            {
                value = stats.Strength;
                return true;
            }

            if (
                field.Equals("endurance", StringComparison.Ordinal) || field.Equals("defense", StringComparison.Ordinal)
            )
            {
                value = stats.Endurance;
                return true;
            }

            if (field.Equals("intelligence", StringComparison.Ordinal))
            {
                value = stats.Intelligence;
                return true;
            }

            if (field.Equals("agility", StringComparison.Ordinal))
            {
                value = stats.Agility;
                return true;
            }

            if (field.Equals("will", StringComparison.Ordinal))
            {
                value = stats.Will;
                return true;
            }
        }

        return false;
    }

    private static long CountMapMonsters(World world, ContentSnapshot content, EntityHandle actor)
    {
        if (actor.IsNone || !world.Entities.IsAlive(actor) || !world.Has<Position>(actor))
        {
            return 0L;
        }

        var mapId = world.Read<Position>(actor).Map;
        var count = 0L;
        var hasMaterializedPlacements = false;
        var hasSpawnComponent = world.Components.TryGet<Spawn>(out _);
        foreach (var npc in world.Query<NpcState, Position>())
        {
            if (hasSpawnComponent && world.Has<Spawn>(npc) && world.Read<Spawn>(npc).SpawnMap == mapId)
            {
                hasMaterializedPlacements = true;
            }

            if (world.Read<Position>(npc).Map != mapId)
            {
                continue;
            }

            hasMaterializedPlacements = true;
            if ((world.Has<VitalPools>(npc) && world.Read<VitalPools>(npc).IsDead) || NpcSight.Apart(world, actor, npc))
            {
                continue;
            }

            var state = world.Read<NpcState>(npc);
            if (content.Definitions.Npcs.TryGet(state.Definition, out var definition) && definition.IsLandmark)
            {
                continue;
            }

            count++;
        }

        if (!hasMaterializedPlacements && content.Maps.TryGet(mapId, out var mapContent))
        {
            foreach (var placement in mapContent.Definition.Npcs)
            {
                if (!content.Definitions.Npcs.TryGet(placement.Npc, out var definition) || !definition.IsLandmark)
                {
                    count += Math.Max(1, placement.Count);
                }
            }
        }

        return count;
    }

    private static long ResolvePartySize(World world, EntityHandle actor, IPartyQuery? parties)
    {
        if (parties is null || actor.IsNone || !world.Entities.IsAlive(actor))
        {
            return 1L;
        }

        var key = world.Entities.Key(actor);
        if (parties.TryGetParty(key, out var party))
        {
            return Math.Max(1, party.MemberCount);
        }

        return 1L;
    }

    private static long NextInRange(ref DeterministicRandom rng, long min, long max)
    {
        if (min >= max)
        {
            return min;
        }

        var span = (ulong)(max - min) + 1UL;
        if (span == 0UL)
        {
            return (long)rng.NextUInt64();
        }

        var offset = rng.NextUInt64() % span;
        return min + (long)offset;
    }
}
