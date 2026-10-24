namespace CryBits.Client.Runtime.Diagnostics;

/// <summary>
/// A point-in-time view of the client runtime counters.
/// </summary>
/// <param name="SnapshotsApplied">Snapshots applied to the replica.</param>
/// <param name="SnapshotsSuperseded">Snapshots discarded as older than the replica.</param>
/// <param name="KeyframeRequests">Keyframe requests raised after a protocol violation or a gap.</param>
/// <param name="CommandsGenerated">Client commands emitted by the input pipeline.</param>
/// <param name="CommandsRejected">Commands the server rejected.</param>
/// <param name="Corrections">Visual corrections started after a reconciliation.</param>
/// <param name="EntitiesSpawned">Entities created across applied snapshots.</param>
/// <param name="EntitiesUpdated">Entities updated across applied snapshots.</param>
/// <param name="EntitiesDespawned">Entities removed across applied snapshots.</param>
/// <param name="ReplicaEntities">Entities currently in the replica.</param>
/// <param name="UnackedCommands">Commands still awaiting acknowledgement.</param>
public readonly record struct ClientDiagnosticsSnapshot(
    long SnapshotsApplied,
    long SnapshotsSuperseded,
    long KeyframeRequests,
    long CommandsGenerated,
    long CommandsRejected,
    long Corrections,
    long EntitiesSpawned,
    long EntitiesUpdated,
    long EntitiesDespawned,
    int ReplicaEntities,
    int UnackedCommands);

/// <summary>
/// Monotonic counters for the client runtime.
/// </summary>
/// <remarks>
/// <para>
/// The counters are plain in-process numbers. They exist so an overlay, a log line, or a test can state
/// what the client did without reaching into the replica, the prediction queue, or the transport, and so
/// a regression such as a keyframe storm or a correction loop is visible without a debugger.
/// </para>
/// <para>
/// Nothing here affects behavior and nothing here reads a clock.
/// </para>
/// </remarks>
public sealed class ClientDiagnostics
{
    private long _snapshotsApplied;
    private long _snapshotsSuperseded;
    private long _keyframeRequests;
    private long _commandsGenerated;
    private long _commandsRejected;
    private long _corrections;
    private long _entitiesSpawned;
    private long _entitiesUpdated;
    private long _entitiesDespawned;

    /// <summary>Records an applied snapshot.</summary>
    /// <param name="spawned">Entities the snapshot created.</param>
    /// <param name="updated">Entities the snapshot updated.</param>
    /// <param name="despawned">Entities the snapshot removed.</param>
    /// <exception cref="ArgumentOutOfRangeException">A count is negative.</exception>
    public void RecordSnapshotApplied(int spawned, int updated, int despawned)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(spawned);
        ArgumentOutOfRangeException.ThrowIfNegative(updated);
        ArgumentOutOfRangeException.ThrowIfNegative(despawned);

        _snapshotsApplied++;
        _entitiesSpawned += spawned;
        _entitiesUpdated += updated;
        _entitiesDespawned += despawned;
    }

    /// <summary>Records a snapshot discarded as superseded.</summary>
    public void RecordSnapshotSuperseded() => _snapshotsSuperseded++;

    /// <summary>Records a keyframe request.</summary>
    public void RecordKeyframeRequested() => _keyframeRequests++;

    /// <summary>Records generated commands.</summary>
    /// <param name="count">The number of commands generated; must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    public void RecordCommandsGenerated(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        _commandsGenerated += count;
    }

    /// <summary>Records a rejected command.</summary>
    public void RecordCommandRejected() => _commandsRejected++;

    /// <summary>Records a started visual correction.</summary>
    public void RecordCorrection() => _corrections++;

    /// <summary>Takes a snapshot of the counters.</summary>
    /// <param name="replicaEntities">The current replica entity count.</param>
    /// <param name="unackedCommands">The current unacknowledged command count.</param>
    /// <returns>The counters and the two gauges.</returns>
    public ClientDiagnosticsSnapshot Capture(int replicaEntities, int unackedCommands)
    {
        return new ClientDiagnosticsSnapshot(
            _snapshotsApplied,
            _snapshotsSuperseded,
            _keyframeRequests,
            _commandsGenerated,
            _commandsRejected,
            _corrections,
            _entitiesSpawned,
            _entitiesUpdated,
            _entitiesDespawned,
            replicaEntities,
            unackedCommands);
    }

    /// <summary>Resets every counter for a new session.</summary>
    public void Reset()
    {
        _snapshotsApplied = 0;
        _snapshotsSuperseded = 0;
        _keyframeRequests = 0;
        _commandsGenerated = 0;
        _commandsRejected = 0;
        _corrections = 0;
        _entitiesSpawned = 0;
        _entitiesUpdated = 0;
        _entitiesDespawned = 0;
    }
}
