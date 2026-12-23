using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CombatComponent = CryBits.Contracts.Components.Combat;
using ProgressionComponent = CryBits.Contracts.Components.Progression;

namespace CryBits.Simulation.Systems.Common;

/// <summary>
/// Who may hurt whom, and who is in a fight. Every damage source between players asks here, so swords,
/// effects and module abilities follow one rule.
/// </summary>
public static class FightRules
{
    /// <summary>
    /// Whether one entity may hurt another. Only pairs of players are ever refused; monsters follow no
    /// protection.
    /// </summary>
    /// <param name="content">The content that carries the maps and rules.</param>
    /// <param name="world">The world of both entities.</param>
    /// <param name="tick">The running tick.</param>
    /// <param name="attacker">The entity that would do harm.</param>
    /// <param name="target">The entity that would take it.</param>
    /// <param name="parties">The parties, or <see langword="null"/> when the host has none.</param>
    /// <param name="reason">Why the harm is refused.</param>
    public static bool MayHurt(
        ContentSnapshot content,
        World world,
        TickContext tick,
        EntityHandle attacker,
        EntityHandle target,
        IPartyQuery? parties,
        out CommandRejectionReason reason)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(world);
        reason = CommandRejectionReason.SafeArea;

        if (attacker == target || !IsPlayer(world, attacker) || !IsPlayer(world, target))
        {
            return true;
        }

        var rules = content.Rules.FairPlay;

        // Someone who attacked a player cannot hide in a safe place afterwards.
        if (!IsAggressor(rules, world, tick, target)
            && (IsSafePlace(content, world, attacker) || IsSafePlace(content, world, target)))
        {
            return false;
        }

        if (!IsFightingAllowed(content, world.Read<Position>(target).Map))
        {
            return false;
        }

        reason = CommandRejectionReason.SameParty;
        if (!rules.PartyCanHurt && InSameParty(world, parties, attacker, target))
        {
            return false;
        }

        reason = CommandRejectionReason.TargetProtected;
        if (IsUnderLevel(rules, world, attacker) || IsUnderLevel(rules, world, target))
        {
            return false;
        }

        return !world.Has<CombatComponent>(target)
            || world.Read<CombatComponent>(target).ProtectedUntilTick <= tick.Tick.Value;
    }

    /// <summary>Whether an entity gave or took a hit recently.</summary>
    public static bool InCombat(FairPlayRules rules, World world, TickContext tick, EntityHandle entity)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(world);
        return world.Has<CombatComponent>(entity)
            && IsRecent(rules, tick, world.Read<CombatComponent>(entity).FightTick);
    }

    /// <summary>The tick until which a player is protected when that protection starts now.</summary>
    public static long ProtectionEnd(FairPlayRules rules, TickContext tick)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return tick.Tick.Value + ((long)rules.ProtectionSeconds * tick.Rate.Hertz);
    }

    /// <summary>Records a hit, which starts or extends the fight of both sides.</summary>
    internal static void RecordHit(
        ContentSnapshot content,
        World world,
        TickContext tick,
        EntityHandle attacker,
        EntityHandle target)
    {
        var now = tick.Tick.Value;
        var pvp = attacker != target && IsPlayer(world, attacker) && IsPlayer(world, target);
        var unprovoked = pvp && !IsAggressor(content.Rules.FairPlay, world, tick, target);

        if (!attacker.IsNone && world.Entities.IsAlive(attacker) && world.Has<CombatComponent>(attacker))
        {
            var state = world.Read<CombatComponent>(attacker);
            using var write = world.Write<CombatComponent>(attacker);
            write.Value = state with
            {
                FightTick = now,
                AggressionTick = unprovoked ? now : state.AggressionTick,
                // Attacking a player gives up one's own protection.
                ProtectedUntilTick = pvp ? 0 : state.ProtectedUntilTick,
            };
        }

        if (world.Has<CombatComponent>(target))
        {
            using var write = world.Write<CombatComponent>(target);
            write.Value = write.Value with { FightTick = now, LastHitTick = now };
        }
    }

    private static bool IsRecent(FairPlayRules rules, TickContext tick, long since) =>
        since != 0 && tick.Tick.Value - since < (long)rules.CombatSeconds * tick.Rate.Hertz;

    private static bool IsAggressor(FairPlayRules rules, World world, TickContext tick, EntityHandle entity) =>
        world.Has<CombatComponent>(entity)
        && IsRecent(rules, tick, world.Read<CombatComponent>(entity).AggressionTick);

    private static bool IsPlayer(World world, EntityHandle entity) =>
        !entity.IsNone && world.Entities.IsAlive(entity) && world.Has<PlayerProfile>(entity) && world.Has<Position>(entity);

    private static bool IsFightingAllowed(ContentSnapshot content, MapId map) =>
        content.Maps.TryGet(map, out var found)
        && found.Definition.FightRule switch
        {
            MapFightRule.Free => true,
            MapFightRule.Safe => false,
            _ => content.Rules.FairPlay.PlayersCanFight,
        };

    private static bool IsSafePlace(ContentSnapshot content, World world, EntityHandle entity)
    {
        var position = world.Read<Position>(entity);
        if (!content.Maps.TryGet(position.Map, out var map))
        {
            return false;
        }

        if (map.Definition.FightRule == MapFightRule.Safe)
        {
            return true;
        }

        foreach (var area in map.Definition.Areas)
        {
            if (area.Kind == MapAreaKind.Safe && area.Rect.Contains(position.World))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUnderLevel(FairPlayRules rules, World world, EntityHandle entity) =>
        rules.ProtectedBelowLevel > 0
        && world.Has<ProgressionComponent>(entity)
        && world.Read<ProgressionComponent>(entity).Level < rules.ProtectedBelowLevel;

    private static bool InSameParty(World world, IPartyQuery? parties, EntityHandle left, EntityHandle right)
    {
        if (parties is null || !parties.TryGetParty(world.Entities.Key(left), out var party))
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
}
