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
/// A set holds at least one and at most <see cref="MaxFragmentCount"/> fragments. The cap is a contract
/// bound, not a transport limit: it keeps a malicious or corrupt set from making the receiver allocate an
/// unbounded reassembly buffer, and it must agree with the protocol's decoder.
/// </para>
/// <para>
/// <see cref="Payload"/> aliases the sender's buffer; it is not copied. Record equality compares the
/// memory handle, not the bytes, so two fragments built from equal but distinct buffers are different
/// values and two fragments sharing one buffer are equal. Compare <see cref="Payload"/> contents
/// explicitly when the bytes are what matters.
/// </para>
/// </remarks>
public readonly record struct SnapshotFragment
{
    /// <summary>The largest number of fragments one snapshot may be split into.</summary>
    public const byte MaxFragmentCount = 64;

    /// <summary>Creates a snapshot fragment.</summary>
    /// <param name="snapshotSequence">The sequence of the snapshot the fragment belongs to.</param>
    /// <param name="fragmentIndex">The zero-based index of this fragment.</param>
    /// <param name="fragmentCount">
    /// The total number of fragments in the set; must be between one and
    /// <see cref="MaxFragmentCount"/>.
    /// </param>
    /// <param name="payload">The encoded bytes of this fragment.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="fragmentCount"/> is zero or larger than <see cref="MaxFragmentCount"/>, or
    /// <paramref name="fragmentIndex"/> is not smaller than <paramref name="fragmentCount"/>.
    /// </exception>
    public SnapshotFragment(
        uint snapshotSequence,
        byte fragmentIndex,
        byte fragmentCount,
        ReadOnlyMemory<byte> payload)
    {
        if (fragmentCount is 0 or > MaxFragmentCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(fragmentCount),
                fragmentCount,
                $"A fragmented snapshot needs between one and {MaxFragmentCount} fragments.");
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
    /// <remarks>Never zero and never larger than <see cref="MaxFragmentCount"/>.</remarks>
    public byte FragmentCount { get; }

    /// <summary>Gets the encoded bytes of this fragment.</summary>
    /// <remarks>Aliases the sender's buffer; equality of this record compares the handle, not the bytes.</remarks>
    public ReadOnlyMemory<byte> Payload { get; }
}
