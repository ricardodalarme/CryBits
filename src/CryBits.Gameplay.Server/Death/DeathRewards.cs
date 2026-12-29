using CryBits.Content.Definitions.Combat;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Death;

/// <summary>
/// Settles the immediate consequences of a death: clears transient combat and movement state, emits
/// the death fact, takes player death experience, and awards kill experience (including party splits).
/// </summary>
internal sealed class DeathRewards(IPartyQuery? parties)
{
    private readonly IPartyQuery? _parties = parties;

    /// <summary>Clears the transient combat state, snaps the corpse to its tile, and emits the death fact.</summary>
    internal static EntityHandle? ResolveDeath(
        in SystemContext context,
        World world,
        EntityHandle handle,
        ReadOnlySpan<DamageDealtEvent> damage
    )
    {
        var position = world.Read<Position>(handle);
        var center = position.Tile.ToWorldCenter();

        if (position.World != center)
        {
            position = position with { World = center };
            using var write = world.Write<Position>(handle);
            write.Value = position;
        }

        if (world.Has<AttackState>(handle))
        {
            using var write = world.Write<AttackState>(handle);
            write.Value = new AttackState(EntityHandle.None, 0, 0);
        }

        if (world.Has<Aggro>(handle))
        {
            using var write = world.Write<Aggro>(handle);
            write.Value = new Aggro(EntityHandle.None, 0, 0);
        }

        if (world.Has<PathFollow>(handle))
        {
            using var write = world.Write<PathFollow>(handle);
            write.Value = PathFollow.Empty;
        }

        if (world.Has<MovementState>(handle))
        {
            var movement = world.Read<MovementState>(handle);
            using var write = world.Write<MovementState>(handle);
            write.Value = new MovementState(0, MovementMode.Walk, movement.SpeedUnitsPerTick, Moving: false);
        }

        if (world.Has<ZoneTransfer>(handle) && world.Read<ZoneTransfer>(handle).HasTarget)
        {
            using var write = world.Write<ZoneTransfer>(handle);
            write.Value = default;
        }

        var killer = CreditPlayer(world, handle, FindKiller(world, handle, damage));
        context.Events?.Emit(new EntityDiedEvent(handle, killer, context.Tick.Tick));
        return killer;
    }

    /// <summary>Takes the share of the level's experience the map's death rule asks for.</summary>
    internal static void TakeExperience(in SystemContext context, World world, EntityHandle handle)
    {
        if (!world.Has<ProgressionState>(handle))
        {
            return;
        }

        var progression = world.Read<ProgressionState>(handle);
        context.Content.Definitions.Classes.TryGet(world.Read<PlayerProfile>(handle).Class, out var characterClass);
        var left = DeathPenalty.ExperienceAfter(
            context.Content.Rules.Progression,
            characterClass,
            progression.Level,
            progression.Experience,
            DeathPenalty.Percent(context.Content.Rules.Death, DeathMap(context, world, handle), progression.Level)
        );
        if (left != progression.Experience)
        {
            using var write = world.Write<ProgressionState>(handle);
            write.Value = progression with { Experience = left };
        }
    }

    // A dead character stays where it died, so its position names the map whose rules apply.
    internal static MapDefinition? DeathMap(in SystemContext context, World world, EntityHandle handle) =>
        context.Content.Maps.TryGet(world.Read<Position>(handle).Map, out var map) ? map.Definition : null;

    /// <summary>
    /// Gives the NPC's experience reward to a player killer. When the killer is in a party, the authored
    /// party share of the reward is split evenly among the killer and the living members on the killer's
    /// map; the killer also keeps the part that is not shared, and the division remainder is dropped.
    /// </summary>
    internal void AwardKill(in SystemContext context, World world, EntityHandle killer, in NpcState npc)
    {
        if (
            !world.Has<PlayerProfile>(killer)
            || !context.Content.Definitions.Npcs.TryGet(npc.Definition, out var definition)
            || definition.ExperienceReward <= 0
        )
        {
            return;
        }

        var rules = context.Content.Rules.Progression;
        var reward = definition.ExperienceReward;
        Span<EntityHandle> sharers = stackalloc EntityHandle[PartyRegistry.MaxMembers];
        var count = CollectSharers(world, killer, sharers);
        if (count < 2)
        {
            GiveKillExperience(context, killer, reward, definition.Level, 1);
            return;
        }

        var pool = PartyExperienceSplit.PartyPool(reward, rules.PartySharePercent);
        var share = PartyExperienceSplit.ShareOfPool(pool, count);

        for (var index = 0; index < count; index++)
        {
            var member = sharers[index];
            GiveKillExperience(
                context,
                member,
                member == killer ? reward - pool + share : share,
                definition.Level,
                count
            );
        }
    }

    // A player who helped bring an NPC down is not robbed of the kill by another NPC landing the last blow.
    private static EntityHandle? CreditPlayer(World world, EntityHandle victim, EntityHandle? killer)
    {
        if (killer is not { } last0 || !world.Entities.IsAlive(last0))
        {
            return killer;
        }

        var last = FightRules.Credit(world, last0);
        if (!world.Has<NpcState>(last) || !world.Components.TryGet<NpcMind>(out _) || !world.Has<NpcMind>(victim))
        {
            return last;
        }

        var found = last;
        var most = 0;
        var mind = world.Read<NpcMind>(victim);
        for (var slot = 0; slot < NpcMind.ThreatCapacity; slot++)
        {
            var entry = mind.Threat[slot];
            if (!mind.HarmedBy(slot) || entry.Amount <= most || entry.Foe.IsNone || !world.Entities.IsAlive(entry.Foe))
            {
                continue;
            }

            var credited = FightRules.Credit(world, entry.Foe);
            if (world.Entities.IsAlive(credited) && world.Has<PlayerProfile>(credited))
            {
                (found, most) = (credited, entry.Amount);
            }
        }

        return found;
    }

    /// <summary>Collects the killer's party members that share a kill, in join order.</summary>
    private int CollectSharers(World world, EntityHandle killer, Span<EntityHandle> sharers)
    {
        if (_parties is null || !world.Has<Position>(killer))
        {
            return 0;
        }

        Span<EntityKey> members = stackalloc EntityKey[PartyRegistry.MaxMembers];
        var memberCount = _parties.CopyPartyMembers(world.Entities.Key(killer), members);
        var map = world.Read<Position>(killer).Map;
        var count = 0;

        for (var index = 0; index < memberCount; index++)
        {
            foreach (var player in world.Query<PlayerProfile, VitalPools, Position>())
            {
                if (world.Entities.Key(player) != members[index])
                {
                    continue;
                }

                if (
                    player == killer
                    || (!world.Read<VitalPools>(player).IsDead && world.Read<Position>(player).Map == map)
                )
                {
                    sharers[count++] = player;
                }

                break;
            }
        }

        return count;
    }

    // Scales one member's part by the level gap to the enemy and the party bonus before awarding it.
    private static void GiveKillExperience(
        in SystemContext context,
        EntityHandle handle,
        long amount,
        int enemyLevel,
        int sharers
    )
    {
        var rules = context.Content.Rules.Progression;
        if (context.World.Has<ProgressionState>(handle))
        {
            var level = context.World.Read<ProgressionState>(handle).Level;
            amount = ExperienceCurve.ScaleForLevelDifference(
                amount,
                level,
                enemyLevel,
                rules.LevelDifferenceScalePercent
            );
        }

        GiveExperience(
            context,
            handle,
            ExperienceCurve.ApplyBonuses(
                amount,
                rules.ExperienceBonusPerMille,
                sharers,
                rules.PartyBonusPerMemberPerMille,
                restedBonusPerMille: 0
            )
        );
    }

    /// <summary>Publishes one award and applies it in the same phase.</summary>
    private static void GiveExperience(in SystemContext context, EntityHandle handle, long amount)
    {
        if (amount <= 0)
        {
            return;
        }

        context.Events?.Emit(new ExperienceAwardedEvent(handle, amount, context.Tick.Tick));
        Progression.LevelingSystem.Award(context, handle, amount);
    }

    /// <summary>Finds the last live attacker credited with the killing blow.</summary>
    private static EntityHandle? FindKiller(World world, EntityHandle victim, ReadOnlySpan<DamageDealtEvent> damage)
    {
        for (var i = damage.Length - 1; i >= 0; i--)
        {
            var hit = damage[i];
            if (hit.Victim != victim || hit.Attacker == victim || hit.Amount <= 0 || hit.Outcome == HitOutcome.Heal)
            {
                continue;
            }

            var credit = hit.Credit ?? FightRules.Credit(world, hit.Attacker);
            if (!world.Entities.IsAlive(credit))
            {
                continue;
            }

            return credit;
        }

        return null;
    }
}
