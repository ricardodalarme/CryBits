namespace CryBits.Client.Events;

/// <summary>A keyframe replaced the replica's live set; rebuild per-entity UI state.</summary>
public sealed record ReplicaResetRaised : ClientEvent
{
    /// <summary>Creates a replica-reset event.</summary>
    /// <param name="serverTick">The authoritative tick of the keyframe.</param>
    /// <returns>The event.</returns>
    /// <remarks>
    /// Published once per keyframe that replaces a non-empty live set, before the spawns of the new set.
    /// The subject is empty: the reset is about the whole replica, not one entity.
    /// </remarks>
    public static ReplicaResetRaised Create(ulong serverTick) => new() { ServerTick = serverTick };
}
