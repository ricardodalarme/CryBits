using CryBits.Contracts.Events;
using CryBits.Networking.Snapshots;
using CryBits.Contracts.Components;

namespace CryBits.Server.Replication;

/// <summary>
/// Decides which simulation components of an entity reach an observer's snapshot.
/// </summary>
/// <remarks>
/// <para>
/// The W5-D spawn policy only declares the components a spawn must carry; it says nothing about
/// privacy or about server-only state. This policy is the replication projection rule:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <b>Public</b> for every kind: <c>Position</c>, <c>Movement</c>, <c>Vitals</c>, and
/// <c>Appearance</c>. An NPC and a ground item get their <c>Appearance</c> synthesized from content
/// (ADR-050) because the simulation archetype does not carry one.
/// </description></item>
/// <item><description>
/// <b>Public per kind</b>: <c>PlayerProfile</c> for a player, <c>Equipment</c> for a player because worn
/// items are visible on the avatar (ADR-080), <c>NpcState</c> for an NPC (the ADR-050 spawn mask
/// requires it), and <c>GroundItem</c> for a ground stack.
/// </description></item>
/// <item><description>
/// <b>Owner only</b>: <c>Inventory</c>, <c>Hotbar</c>, <c>Progression</c>, and <c>QuestLog</c>. They
/// describe the private sheet of the player that owns them, so another observer never receives them.
/// </description></item>
/// <item><description>
/// <b>Never</b>: <c>Combat</c>, <c>Aggro</c>, <c>PathFollow</c>, <c>Spawn</c>, <c>ShopSession</c>,
/// <c>DialogueSession</c>, and <c>ZoneTransfer</c>. Each holds a process-local handle or server
/// bookkeeping, and a client predicts movement or learns the outcome from a gameplay event instead.
/// </description></item>
/// </list>
/// <para>
/// The rule is a record so a host can override it by deriving one, exactly like
/// <see cref="SnapshotSpawnPolicy"/>. The default is total: every component id is classified.
/// </para>
/// </remarks>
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
            case SnapshotComponentId.Vitals:
            case SnapshotComponentId.Appearance:
                return true;

            case SnapshotComponentId.ActiveStatuses:
            case SnapshotComponentId.Casting:
            case SnapshotComponentId.Emote:
                return kind is EntityKind.Player or EntityKind.Npc;

            case SnapshotComponentId.PlayerProfile:
            case SnapshotComponentId.NameStyle:
                return kind == EntityKind.Player;

            case SnapshotComponentId.Equipment:
                return kind == EntityKind.Player;

            case SnapshotComponentId.NpcState:
                return kind == EntityKind.Npc;

            case SnapshotComponentId.GroundItem:
                return kind == EntityKind.GroundItem;

            case SnapshotComponentId.Inventory:
            case SnapshotComponentId.Hotbar:
            case SnapshotComponentId.Progression:
            case SnapshotComponentId.QuestLog:
            case SnapshotComponentId.CustomVitals:
            case SnapshotComponentId.Spellbook:
            case SnapshotComponentId.EventViews:
            case SnapshotComponentId.TextValues:
                return kind == EntityKind.Player && isOwner;

            default:
                // Combat, Aggro, PathFollow, Spawn, ShopSession, and ZoneTransfer are server-only; an
                // id this build does not classify is never replicated either.
                return false;
        }
    }
}
