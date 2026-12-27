using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Server.Party;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Progression;

namespace CryBits.Gameplay.Server.Vitals;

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

        if (NpcSight.Apart(world, attacker, target))
        {
            reason = CommandRejectionReason.NotVisible;
            return false;
        }

        if (attacker != target && IsUntouchable(content, world, target))
        {
            reason = CommandRejectionReason.TargetProtected;
            return false;
        }

        if (attacker == target || !IsPlayer(world, attacker) || !IsPlayer(world, target))
        {
            return true;
        }

        var rules = content.Rules.FairPlay;

        // Someone who attacked a player loses the cover of safe places and maps, and of their protection.
        var aggressor = IsAggressor(rules, world, tick, target);
        if (!aggressor && IsSheltered(content, world, attacker, target))
        {
            return false;
        }

        reason = CommandRejectionReason.SameParty;
        if (!rules.PartyCanHurt && InSameParty(world, parties, attacker, target))
        {
            return false;
        }

        reason = CommandRejectionReason.TargetProtected;
        if (IsUnderLevel(rules, world, attacker) || IsUnderLevel(rules, world, target)
            || IsTooFarApart(rules, world, attacker, target))
        {
            return false;
        }

        if (aggressor)
        {
            return true;
        }

        // Talking or shopping protects only someone who is not fighting.
        if (rules.ProtectWhileBusy && IsBusy(world, target) && !InCombat(world, tick, target))
        {
            return false;
        }

        return !world.Has<AttackState>(target)
            || world.Read<AttackState>(target).ProtectedUntilTick <= tick.Tick.Value;
    }

    /// <summary>Whether an NPC cannot be harmed at all: by its definition, or while it walks back.</summary>
    internal static bool IsUntouchable(ContentSnapshot content, World world, EntityHandle target) =>
        !target.IsNone
        && world.Entities.IsAlive(target)
        && world.Components.TryGet<NpcState>(out _)
        && world.Has<NpcState>(target)
        && ((content.Definitions.Npcs.TryGet(world.Read<NpcState>(target).Definition, out var npc) && npc.Unattackable)
            || (world.Components.TryGet<NpcMind>(out _) && world.Has<NpcMind>(target) && world.Read<NpcMind>(target).Returning));

    /// <summary>
    /// Whether a player stands in a safe place and has not attacked anyone, for harm whose author is gone.
    /// </summary>
    internal static bool IsInShelter(ContentSnapshot content, World world, TickContext tick, EntityHandle target) =>
        IsPlayer(world, target)
        && !IsAggressor(content.Rules.FairPlay, world, tick, target)
        && IsSafePlace(content, world, target);

    /// <summary>Applies the game's share of damage between players; damage involving a monster is unchanged.</summary>
    /// <param name="rules">The fair play rules.</param>
    /// <param name="world">The world of both entities.</param>
    /// <param name="attacker">The entity doing harm.</param>
    /// <param name="target">The entity taking it.</param>
    /// <param name="damage">The damage before the rule.</param>
    public static int ScaleDamage(FairPlayRules rules, World world, EntityHandle attacker, EntityHandle target, int damage)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(world);
        if (damage <= 0 || attacker == target || !IsPlayer(world, attacker) || !IsPlayer(world, target))
        {
            return damage;
        }

        return (int)Math.Min(int.MaxValue, (long)damage * rules.PlayerDamagePercent / 100);
    }

    /// <summary>Whether an entity is in a fight.</summary>
    /// <param name="world">The world of the entity.</param>
    /// <param name="tick">The running tick.</param>
    /// <param name="entity">The entity to test.</param>
    public static bool InCombat(World world, TickContext tick, EntityHandle entity)
    {
        ArgumentNullException.ThrowIfNull(world);
        return world.Has<AttackState>(entity)
            && world.Read<AttackState>(entity).FightUntilTick > tick.Tick.Value;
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
        var rules = content.Rules.FairPlay;
        // Whoever hits out of safety can be answered, even when the target had it coming.
        var unprovoked = pvp
            && (!IsAggressor(rules, world, tick, target) || IsSheltered(content, world, attacker, target));
        var seconds = pvp ? rules.PlayerCombatSeconds : rules.CombatSeconds;
        var until = seconds > 0 ? now + ((long)seconds * tick.Rate.Hertz) : 0;

        if (!attacker.IsNone && world.Entities.IsAlive(attacker) && world.Has<AttackState>(attacker))
        {
            var state = world.Read<AttackState>(attacker);
            using var write = world.Write<AttackState>(attacker);
            write.Value = state with
            {
                FightUntilTick = Math.Max(state.FightUntilTick, until),
                AggressionTick = unprovoked ? now : state.AggressionTick,
                // Attacking a player gives up one's own protection.
                ProtectedUntilTick = pvp ? 0 : state.ProtectedUntilTick,
            };
        }

        if (world.Has<AttackState>(target))
        {
            using var write = world.Write<AttackState>(target);
            write.Value = write.Value with
            {
                FightUntilTick = Math.Max(write.Value.FightUntilTick, until),
                LastHitTick = now,
            };
        }
    }

    /// <summary>Records help: healing a player who is fighting puts the helper in that fight.</summary>
    internal static void RecordAid(World world, TickContext tick, EntityHandle helper, EntityHandle target)
    {
        if (helper == target || !IsPlayer(world, helper) || !IsPlayer(world, target)
            || !InCombat(world, tick, target) || !world.Has<AttackState>(helper))
        {
            return;
        }

        var until = world.Read<AttackState>(target).FightUntilTick;
        var state = world.Read<AttackState>(helper);
        using var write = world.Write<AttackState>(helper);
        write.Value = state with { FightUntilTick = Math.Max(state.FightUntilTick, until) };
    }

    private static bool IsAggressor(FairPlayRules rules, World world, TickContext tick, EntityHandle entity)
    {
        if (!world.Has<AttackState>(entity))
        {
            return false;
        }

        var since = world.Read<AttackState>(entity).AggressionTick;
        return since != 0 && tick.Tick.Value - since < (long)rules.PlayerCombatSeconds * tick.Rate.Hertz;
    }

    private static bool IsBusy(World world, EntityHandle entity) =>
        (world.Has<DialogueSession>(entity) && world.Read<DialogueSession>(entity).IsOpen)
        || (world.Has<ShopSession>(entity) && world.Read<ShopSession>(entity).IsOpen)
        || (world.Has<BankSession>(entity) && world.Read<BankSession>(entity).IsOpen);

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

    /// <summary>Whether a safe place or the map's rule would keep two players from hurting each other.</summary>
    private static bool IsSheltered(ContentSnapshot content, World world, EntityHandle attacker, EntityHandle target) =>
        IsSafePlace(content, world, attacker)
        || IsSafePlace(content, world, target)
        || !IsFightingAllowed(content, world.Read<Position>(target).Map);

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
        && world.Has<ProgressionState>(entity)
        && world.Read<ProgressionState>(entity).Level < rules.ProtectedBelowLevel;

    private static bool IsTooFarApart(FairPlayRules rules, World world, EntityHandle left, EntityHandle right) =>
        rules.MaxLevelDifference > 0
        && world.Has<ProgressionState>(left)
        && world.Has<ProgressionState>(right)
        && Math.Abs(world.Read<ProgressionState>(left).Level - world.Read<ProgressionState>(right).Level)
            > rules.MaxLevelDifference;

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
