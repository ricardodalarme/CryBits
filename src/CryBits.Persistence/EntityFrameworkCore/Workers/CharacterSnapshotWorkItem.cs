namespace CryBits.Persistence.EntityFrameworkCore.Workers;

/// <summary>
/// The relative urgency of a character snapshot.
/// </summary>
/// <remarks>
/// Lower values win: a disconnect or a shutdown must be written before a routine dirty tick, because the
/// player is about to lose the session.
/// </remarks>
public enum CharacterSnapshotPriority
{
    /// <summary>The host is shutting down; write immediately.</summary>
    Shutdown = 0,

    /// <summary>The player disconnected; write immediately.</summary>
    Disconnect = 1,

    /// <summary>The character changed; write after the debounce window.</summary>
    Dirty = 2,

    /// <summary>Periodic checkpoint; write after the debounce window and yield to everything else.</summary>
    Periodic = 3,
}

/// <summary>
/// One immutable snapshot waiting to be written.
/// </summary>
/// <param name="CharacterId">The character the snapshot belongs to.</param>
/// <param name="Snapshot">The record the server captured; the worker never reads live simulation state.</param>
/// <param name="Priority">The urgency of the write.</param>
public sealed record CharacterSnapshotWorkItem(
    Guid CharacterId,
    Records.CharacterRecord Snapshot,
    CharacterSnapshotPriority Priority
);
