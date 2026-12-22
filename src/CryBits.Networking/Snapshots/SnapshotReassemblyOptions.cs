namespace CryBits.Networking.Snapshots;

/// <summary>
/// Bounds for the receive-side fragment reassembly window.
/// </summary>
/// <param name="WindowMilliseconds">
/// How long an incomplete set is kept. The caller supplies a monotonic clock; the
/// reassembler never reads the wall clock.
/// </param>
/// <param name="MaxPendingSets">How many incomplete snapshots may coexist.</param>
/// <param name="MaxFragmentPayloadBytes">Largest accepted fragment payload.</param>
/// <param name="MaxSnapshotBytes">Largest accepted reassembled snapshot.</param>
public readonly record struct SnapshotReassemblyOptions(
    ulong WindowMilliseconds,
    int MaxPendingSets,
    int MaxFragmentPayloadBytes,
    int MaxSnapshotBytes)
{
    /// <summary>The default short reassembly window.</summary>
    public static SnapshotReassemblyOptions Default => new(
        250,
        8,
        SnapshotFragmentOptions.DefaultMaxFragmentPayloadBytes,
        SnapshotFragmentOptions.DefaultMaxSnapshotBytes);

    /// <summary>Projects the fragment limits this reassembler enforces.</summary>
    public SnapshotFragmentOptions FragmentOptions => new(MaxFragmentPayloadBytes, MaxSnapshotBytes);

    /// <summary>Returns whether every limit is usable.</summary>
    public bool IsValid =>
        WindowMilliseconds > 0
        && MaxPendingSets > 0
        && MaxFragmentPayloadBytes is > 0 and <= ushort.MaxValue
        && MaxSnapshotBytes > 0;
}
