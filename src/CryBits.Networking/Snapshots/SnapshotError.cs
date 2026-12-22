namespace CryBits.Networking.Snapshots;

/// <summary>
/// A structured snapshot rejection.
/// </summary>
/// <param name="Code">Failure classification.</param>
/// <param name="Detail">Deterministic human-readable detail; never <see langword="null"/>.</param>
public readonly record struct SnapshotError(SnapshotErrorCode Code, string Detail)
{
    /// <summary>Returns whether this value describes a failure.</summary>
    public bool IsError => Code != SnapshotErrorCode.None;

    /// <summary>Returns the classification and detail.</summary>
    /// <returns>A deterministic description of the failure.</returns>
    public override string ToString()
    {
        return Code + ": " + (Detail ?? string.Empty);
    }
}
