namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// One MTU-sized piece of a snapshot that was split for transport.
/// </summary>
/// <remarks>
/// <para>
/// A fragment identifies the snapshot it belongs to and its position within the fragment set. The
/// receiver reassembles the set within a short window and drops an incomplete set, so a fragment is
/// never applied on its own.
/// </para>
/// <para>
/// <see cref="Payload"/> aliases the sender's buffer; it is not copied. Equality of this value compares
/// the memory handles, not the bytes, so compare <see cref="Payload"/> contents explicitly when that is
/// what matters.
/// </para>
/// </remarks>
public readonly record struct SnapshotFragment
{
    /// <summary>Creates a snapshot fragment.</summary>
    /// <param name="snapshotSequence">The sequence of the snapshot the fragment belongs to.</param>
    /// <param name="fragmentIndex">The zero-based index of this fragment.</param>
    /// <param name="fragmentCount">The total number of fragments in the set; must be positive.</param>
    /// <param name="payload">The encoded bytes of this fragment.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="fragmentCount"/> is zero, or <paramref name="fragmentIndex"/> is not smaller than
    /// <paramref name="fragmentCount"/>.
    /// </exception>
    public SnapshotFragment(
        uint snapshotSequence,
        byte fragmentIndex,
        byte fragmentCount,
        ReadOnlyMemory<byte> payload)
    {
        if (fragmentCount == 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(fragmentCount),
                fragmentCount,
                "A fragmented snapshot must have at least one fragment.");
        }

        if (fragmentIndex >= fragmentCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(fragmentIndex),
                fragmentIndex,
                $"The fragment index must be smaller than the fragment count ({fragmentCount}).");
        }

        SnapshotSequence = snapshotSequence;
        FragmentIndex = fragmentIndex;
        FragmentCount = fragmentCount;
        Payload = payload;
    }

    /// <summary>Gets the sequence of the snapshot the fragment belongs to.</summary>
    public uint SnapshotSequence { get; }

    /// <summary>Gets the zero-based index of this fragment.</summary>
    public byte FragmentIndex { get; }

    /// <summary>Gets the total number of fragments in the set.</summary>
    public byte FragmentCount { get; }

    /// <summary>Gets the encoded bytes of this fragment.</summary>
    public ReadOnlyMemory<byte> Payload { get; }
}
