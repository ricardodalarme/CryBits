using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Summons;

/// <summary>Ownership, lifetime and limit rules shared by summon spells and the summon system.</summary>
internal static class SummonRules
{
    /// <summary>Whether a summon still exists at the tick and its owner is present on the same map.</summary>
    /// <param name="world">The zone world.</param>
    /// <param name="summon">The summon entity handle.</param>
    /// <param name="state">The summon binding.</param>
    /// <param name="tick">The current tick.</param>
    /// <returns><see langword="true"/> when the summon may act.</returns>
    public static bool IsActive(World world, EntityHandle summon, in SummonState state, long tick)
    {
        if (!world.Entities.IsAlive(summon)
            || !world.Has<NpcState>(summon)
            || world.Read<NpcState>(summon).RespawnTick != 0
            || tick >= state.ExpiresAtTick
            || !world.Has<Position>(summon)
            || !world.Has<VitalPools>(summon)
            || world.Read<VitalPools>(summon).IsDead)
        {
            return false;
        }

        return OwnerValid(world, state, world.Read<Position>(summon));
    }

    /// <summary>Whether the recorded owner is alive, not leaving, and on the same map as the summon.</summary>
    /// <param name="world">The zone world.</param>
    /// <param name="state">The summon binding.</param>
    /// <param name="summonPosition">The summon's position.</param>
    /// <returns><see langword="true"/> when the owner still keeps the summon.</returns>
    public static bool OwnerValid(World world, in SummonState state, in Position summonPosition)
    {
        if (!state.HasOwner
            || !world.Entities.IsAlive(state.Owner)
            || (!state.OwnerKey.IsEmpty && !world.Entities.Key(state.Owner).Equals(state.OwnerKey))
            || !world.Has<Position>(state.Owner))
        {
            return false;
        }

        if (world.Has<VitalPools>(state.Owner) && world.Read<VitalPools>(state.Owner).IsDead)
        {
            return false;
        }

        if (world.Has<ZoneTransfer>(state.Owner) && world.Read<ZoneTransfer>(state.Owner).HasTarget)
        {
            return false;
        }

        return world.Read<Position>(state.Owner).Map == summonPosition.Map;
    }

    /// <summary>Counts live summons of one definition owned by one entity.</summary>
    /// <param name="world">The zone world.</param>
    /// <param name="definition">The summon definition.</param>
    /// <param name="owner">The owner handle.</param>
    /// <param name="tick">The current tick.</param>
    /// <param name="skipped">Handles staged for removal this tick, or <see langword="null"/>.</param>
    /// <returns>The number of live matching summons.</returns>
    public static int ActiveCount(
        World world,
        ContentId<SummonDefinition> definition,
        EntityHandle owner,
        long tick,
        List<EntityHandle>? skipped = null)
    {
        var count = 0;
        foreach (var handle in world.Query<SummonState>())
        {
            if (skipped is not null && skipped.Contains(handle))
            {
                continue;
            }

            var state = world.Read<SummonState>(handle);
            if (state.Definition.Equals(definition)
                && state.Owner == owner
                && IsActive(world, handle, in state, tick))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Whether an owner reached the limit for one summon definition.</summary>
    /// <param name="world">The zone world.</param>
    /// <param name="definition">The summon definition.</param>
    /// <param name="owner">The owner handle.</param>
    /// <param name="limit">The most live summons the owner may have.</param>
    /// <param name="tick">The current tick.</param>
    /// <param name="skipped">Handles staged for removal this tick, or <see langword="null"/>.</param>
    /// <param name="pendingEffects">Queued summon effects that will become requests later this tick.</param>
    /// <param name="pendingRequests">Queued summon requests not yet created this tick.</param>
    /// <returns><see langword="true"/> when existing and pending summons reach <paramref name="limit"/>.</returns>
    /// <remarks>
    /// Queued requests count even when an earlier one may later be refused. The check is deliberately
    /// conservative: a cast at the limit is refused with words instead of paying and silently spawning nothing.
    /// </remarks>
    public static bool AtLimit(
        World world,
        ContentId<SummonDefinition> definition,
        EntityHandle owner,
        int limit,
        long tick,
        List<EntityHandle>? skipped = null,
        int pendingEffects = 0,
        ReadOnlySpan<SummonRequest> pendingRequests = default)
    {
        var count = ActiveCount(world, definition, owner, tick, skipped) + Math.Max(0, pendingEffects);
        for (var index = 0; index < pendingRequests.Length; index++)
        {
            var request = pendingRequests[index];
            if (request.Definition.Equals(definition) && request.Owner == owner)
            {
                count++;
            }
        }

        return count >= limit;
    }
}
