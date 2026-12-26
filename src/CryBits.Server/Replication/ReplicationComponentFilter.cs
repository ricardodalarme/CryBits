using CryBits.Contracts.Common;
using CryBits.Networking.Snapshots;

namespace CryBits.Server.Replication;

/// <summary>
/// Who receives the components that travel in their own layout. Every other component says so itself with
/// <c>[Component(SeenBy = ...)]</c>.
/// </summary>
/// <remarks>The rule is a record so a host can override it by deriving one.</remarks>
public record ReplicationComponentFilter
{
    /// <summary>The default projection rule.</summary>
    public static ReplicationComponentFilter Default { get; } = new();

    /// <summary>Returns whether a component of an entity kind is replicated to an observer.</summary>
    /// <param name="kind">The kind of the entity being encoded.</param>
    /// <param name="componentId">The wire component id.</param>
    /// <param name="isOwner">Whether the observer owns the entity.</param>
    /// <returns><see langword="true"/> when the component travels in the snapshot.</returns>
    public virtual bool IsReplicated(EntityKind kind, ushort componentId, bool isOwner)
    {
        switch (componentId)
        {
            case SnapshotComponentId.Position:
            case SnapshotComponentId.Movement:
            case SnapshotComponentId.Appearance:
                return true;

            // Worn items are visible on the avatar.
            case SnapshotComponentId.Equipment:
                return kind == EntityKind.Player;

            case SnapshotComponentId.Inventory:
            case SnapshotComponentId.Progression:
                return kind == EntityKind.Player && isOwner;

            default:
                return false;
        }
    }
}
