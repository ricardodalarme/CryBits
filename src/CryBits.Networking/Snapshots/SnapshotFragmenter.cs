using System.Globalization;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Splits an encoded snapshot into MTU-sized fragments.
/// </summary>
/// <remarks>
/// <para>
/// The split is deterministic: fragment <c>i</c> always contains the same slice
/// for the same input and limits, so a retransmission or a test can compare
/// bytes. Fragment payloads alias the input memory; the caller keeps it alive
/// until the fragments are written.
/// </para>
/// <para>
/// A set holds between one and <see cref="SnapshotFragment.MaxFragmentCount"/>
/// fragments. A snapshot that needs more than 64 fragments is rejected rather
/// than silently truncated.
/// </para>
/// </remarks>
public static class SnapshotFragmenter
{
    /// <summary>Splits a snapshot with the default limits.</summary>
    /// <param name="snapshotSequence">Sequence of the snapshot being split.</param>
    /// <param name="payload">Encoded snapshot bytes.</param>
    /// <returns>The fragment set or a structured failure.</returns>
    public static SnapshotFragmentationResult Split(uint snapshotSequence, ReadOnlyMemory<byte> payload)
    {
        return Split(snapshotSequence, payload, SnapshotFragmentOptions.Default);
    }

    /// <summary>Splits a snapshot with explicit limits.</summary>
    /// <param name="snapshotSequence">Sequence of the snapshot being split.</param>
    /// <param name="payload">Encoded snapshot bytes.</param>
    /// <param name="options">Fragment and reassembly limits.</param>
    /// <returns>The fragment set or a structured failure.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The limits are not usable.</exception>
    public static SnapshotFragmentationResult Split(
        uint snapshotSequence,
        ReadOnlyMemory<byte> payload,
        SnapshotFragmentOptions options)
    {
        if (!options.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options, "Fragment limits must be positive and fit the wire fields.");
        }

        if (payload.Length > options.MaxSnapshotBytes)
        {
            return Failure(
                SnapshotErrorCode.SnapshotTooLarge,
                "The snapshot carries " + payload.Length.ToString(CultureInfo.InvariantCulture)
                    + " byte(s), exceeding the " + options.MaxSnapshotBytes.ToString(CultureInfo.InvariantCulture)
                    + "-byte reassembly limit.");
        }

        int count = payload.Length == 0
            ? 1
            : (payload.Length + options.MaxFragmentPayloadBytes - 1) / options.MaxFragmentPayloadBytes;

        if (count > SnapshotFragment.MaxFragmentCount)
        {
            return Failure(
                SnapshotErrorCode.SnapshotTooLarge,
                "The snapshot needs " + count.ToString(CultureInfo.InvariantCulture)
                    + " fragment(s), exceeding the " + SnapshotFragment.MaxFragmentCount.ToString(CultureInfo.InvariantCulture)
                    + "-fragment limit.");
        }

        var fragments = new SnapshotFragment[count];
        int offset = 0;
        for (int i = 0; i < count; i++)
        {
            int length = Math.Min(options.MaxFragmentPayloadBytes, payload.Length - offset);
            fragments[i] = new SnapshotFragment(
                snapshotSequence,
                (byte)i,
                (byte)count,
                payload.Slice(offset, length));
            offset += length;
        }

        return new SnapshotFragmentationResult(fragments, null);
    }

    private static SnapshotFragmentationResult Failure(SnapshotErrorCode code, string detail)
    {
        return new SnapshotFragmentationResult(Array.Empty<SnapshotFragment>(), new SnapshotError(code, detail));
    }
}
