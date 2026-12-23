namespace CryBits.Server.Persistence;

/// <summary>The outcome of an administrative save-all request.</summary>
/// <param name="Requested">The number of active character snapshots offered.</param>
/// <param name="Rejected">The number the save queue refused.</param>
/// <param name="Pending">The number still pending at the deadline.</param>
/// <param name="Flushed">Whether every accepted snapshot was written before the deadline.</param>
public readonly record struct CharacterSaveAllResult(
    int Requested,
    int Rejected,
    int Pending,
    bool Flushed);
