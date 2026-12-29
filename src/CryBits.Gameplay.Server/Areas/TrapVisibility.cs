using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Areas;

/// <summary>Hidden traps are shown only to their owner, their party, and a viewer that detects them.</summary>
public sealed class TrapVisibility : IEntityVisibilityRule
{
    /// <inheritdoc />
    public bool CanSee(
        ContentSnapshot? content,
        World world,
        EntityHandle viewer,
        EntityHandle entity,
        ReadOnlySpan<EntityKey> partyKeys
    ) => !TrapSight.Hidden(content, world, viewer, partyKeys, entity);
}
