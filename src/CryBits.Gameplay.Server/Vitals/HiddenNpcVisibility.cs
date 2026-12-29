using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Vitals;

/// <summary>An NPC a player hid is not shown to that player.</summary>
public sealed class HiddenNpcVisibility : IEntityVisibilityRule
{
    /// <inheritdoc />
    public bool CanSee(
        ContentSnapshot? content,
        World world,
        EntityHandle viewer,
        EntityHandle entity,
        ReadOnlySpan<EntityKey> partyKeys
    ) => !NpcSight.Apart(world, viewer, entity);
}
