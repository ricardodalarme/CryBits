using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Modules;

/// <summary>Answers whether one player may see an entity.</summary>
public interface IEntityVisibilityRule
{
    /// <summary>Whether <paramref name="viewer"/> may see <paramref name="entity"/>.</summary>
    /// <param name="content">The pinned content, or <see langword="null"/> when none is pinned.</param>
    /// <param name="world">The zone world.</param>
    /// <param name="viewer">The viewer's entity handle.</param>
    /// <param name="entity">The candidate entity.</param>
    /// <param name="partyKeys">The viewer's party member keys, sorted.</param>
    /// <returns><see langword="true"/> when the entity may be sent to the viewer.</returns>
    bool CanSee(
        ContentSnapshot? content,
        World world,
        EntityHandle viewer,
        EntityHandle entity,
        ReadOnlySpan<EntityKey> partyKeys
    );
}
