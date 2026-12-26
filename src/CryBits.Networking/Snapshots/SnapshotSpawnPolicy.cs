using CryBits.Contracts.Common;
namespace CryBits.Networking.Snapshots;

/// <summary>
/// Replication policy that decides which components a spawn must carry.
/// </summary>
/// <remarks>
/// <para>
/// A spawn is all-or-nothing, so a spawn that omits a component the client needs
/// to construct the entity is rejected rather than delivered partially.
/// </para>
/// <para>
/// The default table is the protocol's replication baseline. A server may derive
/// a policy from content rules by overriding <see cref="RequiredMask"/>; the
/// protocol package only enforces the mask and never reads simulation types.
/// </para>
/// <para>
/// The projection obligation is explicit. An NPC spawn carries the simulation-owned
/// core components (<c>Position</c>, <c>MovementState</c>, <c>VitalPools</c>, <c>NpcState</c>)
/// but not <c>Appearance</c>: the W7-D/W7-F projection synthesizes the renderable
/// avatar from <c>NpcDefinition.Sprite</c> before encoding the spawn, so requiring
/// <c>Appearance</c> here would reject every authoritative NPC spawn. A ground-item
/// spawn carries <c>Position</c> and <c>GroundItem</c>; the projection derives the
/// icon and label from the referenced <c>ItemDefinition</c>. Player and effect spawns
/// still require <c>Appearance</c>, because neither resolves a definition the client
/// could render from.
/// </para>
/// </remarks>
public record SnapshotSpawnPolicy
{
    /// <summary>The default replication baseline.</summary>
    public static SnapshotSpawnPolicy Default { get; } = new();

    /// <summary>Returns the components a spawn of <paramref name="kind"/> must carry.</summary>
    /// <param name="kind">Entity kind being spawned.</param>
    /// <returns>A mask of <see cref="SnapshotComponentId"/> bits, or zero for no requirement.</returns>
    public virtual ulong RequiredMask(EntityKind kind)
    {
        return kind switch
        {
            EntityKind.Player =>
                SnapshotComponentId.Mask(SnapshotComponentId.Position)
                | SnapshotComponentId.Mask(SnapshotComponentId.Movement)
                | SnapshotComponentId.Mask(SnapshotComponentId.Vitals)
                | SnapshotComponentId.Mask(SnapshotComponentId.Appearance)
                | SnapshotComponentId.Mask(SnapshotComponentId.PlayerProfile),
            EntityKind.Npc =>
                SnapshotComponentId.Mask(SnapshotComponentId.Position)
                | SnapshotComponentId.Mask(SnapshotComponentId.Movement)
                | SnapshotComponentId.Mask(SnapshotComponentId.Vitals)
                | SnapshotComponentId.Mask(SnapshotComponentId.NpcState),
            EntityKind.GroundItem =>
                SnapshotComponentId.Mask(SnapshotComponentId.Position)
                | SnapshotComponentId.Mask(SnapshotComponentId.GroundItem),
            EntityKind.Effect =>
                SnapshotComponentId.Mask(SnapshotComponentId.Position)
                | SnapshotComponentId.Mask(SnapshotComponentId.Appearance),
            _ => 0,
        };
    }
}
