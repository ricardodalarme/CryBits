namespace CryBits.Networking.Snapshots;

/// <summary>Outcome of splitting one snapshot into fragments.</summary>
/// <param name="Fragments">Fragments in index order; empty on failure.</param>
/// <param name="Error">Structured failure, or <see langword="null"/> on success.</param>
public readonly record struct SnapshotFragmentationResult(
    IReadOnlyList<SnapshotFragment> Fragments,
    SnapshotError? Error)
{
    /// <summary>Returns whether the split succeeded.</summary>
    public bool Success => Error is null;
}
