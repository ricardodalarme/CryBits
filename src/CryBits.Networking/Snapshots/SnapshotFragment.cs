namespace CryBits.Networking.Snapshots;

/// <summary>
/// One MTU-sized piece of a snapshot that was split for transport.
/// </summary>
/// <param name="SnapshotSequence">The sequence of the snapshot the fragment belongs to.</param>
/// <param name="FragmentIndex">The zero-based index of this fragment.</param>
/// <param name="FragmentCount">The total number of fragments in the set.</param>
/// <param name="Payload">The encoded bytes of this fragment.</param>
/// <remarks>
/// <para>
/// A set holds at least one and at most <see cref="MaxFragmentCount"/> fragments.
/// The receiver reassembles the set within a short window and drops an incomplete
/// set, so a fragment is never applied on its own.
/// </para>
/// <para>
/// This value can represent a malformed fragment: validation belongs to
/// <see cref="SnapshotFragmentCodec"/> on the wire and to
/// <see cref="SnapshotReassembler"/> in the receive path, both of which report a
/// structured <see cref="SnapshotError"/> instead of throwing.
/// </para>
/// </remarks>
public readonly record struct SnapshotFragment(
    uint SnapshotSequence,
    byte FragmentIndex,
    byte FragmentCount,
    ReadOnlyMemory<byte> Payload)
{
    /// <summary>The largest number of fragments one snapshot may be split into.</summary>
    public const byte MaxFragmentCount = 64;
}
