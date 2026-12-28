namespace CryBits.Networking.Snapshots;

/// <summary>A complete snapshot reassembled from a fragment set.</summary>
/// <param name="SnapshotSequence">Sequence of the reassembled snapshot.</param>
/// <param name="FragmentCount">Number of fragments that were combined.</param>
/// <param name="Payload">The complete encoded snapshot payload.</param>
public readonly record struct ReassembledSnapshot(
    uint SnapshotSequence,
    byte FragmentCount,
    ReadOnlyMemory<byte> Payload
);
