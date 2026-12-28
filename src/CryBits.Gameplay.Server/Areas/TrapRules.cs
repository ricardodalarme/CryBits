using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Areas;

/// <summary>Shared trap ownership counting for spell checks and the area system.</summary>
internal static class TrapRules
{
    /// <summary>Whether an owner has reached the trap limit of one definition in the world.</summary>
    /// <param name="world">The zone world.</param>
    /// <param name="definition">The trap area definition.</param>
    /// <param name="owner">The owner handle.</param>
    /// <param name="limit">The most live traps of the definition the owner may have.</param>
    /// <param name="skipped">Handles staged for removal this tick, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the owner has at least <paramref name="limit"/> live traps.</returns>
    public static bool AtLimit(
        World world,
        ContentId<AreaDefinition> definition,
        EntityHandle owner,
        int limit,
        List<EntityHandle>? skipped = null
    )
    {
        var count = 0;
        foreach (var area in world.Query<AreaState>())
        {
            if (skipped is not null && skipped.Contains(area))
            {
                continue;
            }

            var state = world.Read<AreaState>(area);
            if (!state.Definition.Equals(definition) || state.Source != owner)
            {
                continue;
            }

            count++;
            if (count >= limit)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether an owner has reached the trap limit including spawn requests already queued this tick.</summary>
    /// <param name="world">The zone world.</param>
    /// <param name="definition">The trap area definition.</param>
    /// <param name="owner">The owner handle.</param>
    /// <param name="limit">The most live traps of the definition the owner may have.</param>
    /// <param name="pending">Spawn requests queued for the area system this tick.</param>
    /// <returns><see langword="true"/> when existing and pending traps reach <paramref name="limit"/>.</returns>
    /// <remarks>
    /// Every queued request counts, even one another check may later refuse. The count is deliberately
    /// conservative so a cast at the limit is refused with words instead of paying and silently spawning nothing.
    /// </remarks>
    public static bool AtLimit(
        World world,
        ContentId<AreaDefinition> definition,
        EntityHandle owner,
        int limit,
        ReadOnlySpan<AreaSpawnRequest> pending
    )
    {
        var count = 0;
        foreach (var area in world.Query<AreaState>())
        {
            var state = world.Read<AreaState>(area);
            if (!state.Definition.Equals(definition) || state.Source != owner)
            {
                continue;
            }

            count++;
            if (count >= limit)
            {
                return true;
            }
        }

        foreach (var request in pending)
        {
            if (!request.Definition.Equals(definition) || request.Source != owner)
            {
                continue;
            }

            count++;
            if (count >= limit)
            {
                return true;
            }
        }

        return false;
    }
}
