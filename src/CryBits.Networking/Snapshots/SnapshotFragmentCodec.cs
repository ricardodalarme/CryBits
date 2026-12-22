using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Encodes and decodes one snapshot fragment.
/// </summary>
/// <remarks>
/// <para>
/// The wire shape is <c>u32 snapshot_seq, u8 fragment_index, u8 fragment_count,
/// u16 payload_length, payload</c>, little-endian. The fragment travels inside a
/// snapshot datagram frame; the frame boundary is not reused as the fragment
/// boundary because a fragment set describes one snapshot across several
/// datagrams.
/// </para>
/// <para>
/// Decoding never throws for malformed input. Encoding throws
/// <see cref="ArgumentException"/> for an inconsistent fragment, because that is
/// a caller defect rather than untrusted input.
/// </para>
/// </remarks>
public static class SnapshotFragmentCodec
{
    /// <summary>Size of the fragment prefix in bytes.</summary>
    public const int HeaderSize = 8;

    /// <summary>Encodes one fragment with the default limits.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="fragment">Fragment to encode.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The fragment is inconsistent with the wire contract.</exception>
    public static void Write(IBufferWriter<byte> writer, in SnapshotFragment fragment)
    {
        Write(writer, fragment, SnapshotFragmentOptions.Default);
    }

    /// <summary>Encodes one fragment with explicit limits.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="fragment">Fragment to encode.</param>
    /// <param name="options">Fragment limits.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The fragment is inconsistent with the wire contract.</exception>
    public static void Write(
        IBufferWriter<byte> writer,
        in SnapshotFragment fragment,
        SnapshotFragmentOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Validate(fragment, options, nameof(fragment));

        int total = HeaderSize + fragment.Payload.Length;
        Span<byte> destination = writer.GetSpan(total);
        BinaryPrimitives.WriteUInt32LittleEndian(destination, fragment.SnapshotSequence);
        destination[4] = fragment.FragmentIndex;
        destination[5] = fragment.FragmentCount;
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(6), (ushort)fragment.Payload.Length);
        fragment.Payload.Span.CopyTo(destination.Slice(HeaderSize));
        writer.Advance(total);
    }

    /// <summary>Decodes one fragment with the default limits.</summary>
    /// <param name="payload">Fragment bytes, exactly as encoded.</param>
    /// <returns>The decoded fragment or a structured failure. Never throws for malformed input.</returns>
    public static SnapshotFragmentReadResult Read(ReadOnlySequence<byte> payload)
    {
        return Read(payload, SnapshotFragmentOptions.Default);
    }

    /// <summary>Decodes one fragment with explicit limits.</summary>
    /// <param name="payload">Fragment bytes, exactly as encoded.</param>
    /// <param name="options">Fragment limits.</param>
    /// <returns>The decoded fragment or a structured failure. Never throws for malformed input.</returns>
    public static SnapshotFragmentReadResult Read(
        ReadOnlySequence<byte> payload,
        SnapshotFragmentOptions options)
    {
        if (!options.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options, "Fragment limits must be positive.");
        }

        if (payload.Length > HeaderSize + options.MaxFragmentPayloadBytes)
        {
            return Failure(
                SnapshotErrorCode.OversizeFragment,
                "The fragment carries " + payload.Length.ToString(CultureInfo.InvariantCulture)
                    + " byte(s), exceeding the configured limit.");
        }

        if (payload.Length < HeaderSize)
        {
            return Failure(
                SnapshotErrorCode.TruncatedPayload,
                "A fragment needs " + HeaderSize.ToString(CultureInfo.InvariantCulture)
                    + " header byte(s) but the payload carries " + payload.Length.ToString(CultureInfo.InvariantCulture) + ".");
        }

        ReadOnlySpan<byte> span = payload.IsSingleSegment ? payload.FirstSpan : payload.ToArray();
        uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(span);
        byte index = span[4];
        byte count = span[5];
        ushort length = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6));

        if (length != span.Length - HeaderSize)
        {
            return Failure(
                SnapshotErrorCode.TruncatedPayload,
                "The fragment declares " + length.ToString(CultureInfo.InvariantCulture)
                    + " payload byte(s) but carries " + (span.Length - HeaderSize).ToString(CultureInfo.InvariantCulture) + ".");
        }

        if (count is 0 or > SnapshotFragment.MaxFragmentCount)
        {
            return Failure(
                SnapshotErrorCode.InvalidFragmentCount,
                "Fragment count " + count.ToString(CultureInfo.InvariantCulture)
                    + " is outside 1.." + SnapshotFragment.MaxFragmentCount.ToString(CultureInfo.InvariantCulture) + ".");
        }

        if (index >= count)
        {
            return Failure(
                SnapshotErrorCode.InvalidFragmentIndex,
                "Fragment index " + index.ToString(CultureInfo.InvariantCulture)
                    + " is not smaller than the count " + count.ToString(CultureInfo.InvariantCulture) + ".");
        }

        if (length > options.MaxFragmentPayloadBytes)
        {
            return Failure(
                SnapshotErrorCode.OversizeFragment,
                "The fragment payload exceeds the " + options.MaxFragmentPayloadBytes.ToString(CultureInfo.InvariantCulture)
                    + "-byte limit.");
        }

        return new SnapshotFragmentReadResult(
            true,
            new SnapshotFragment(sequence, index, count, span.Slice(HeaderSize).ToArray()),
            null);
    }

    internal static void Validate(in SnapshotFragment fragment, SnapshotFragmentOptions options, string parameterName)
    {
        if (!options.IsValid)
        {
            throw new ArgumentOutOfRangeException(parameterName, options, "Fragment limits must be positive.");
        }

        if (fragment.FragmentCount is 0 or > SnapshotFragment.MaxFragmentCount)
        {
            throw new ArgumentException(
                "Fragment count " + fragment.FragmentCount.ToString(CultureInfo.InvariantCulture)
                    + " is outside 1.." + SnapshotFragment.MaxFragmentCount.ToString(CultureInfo.InvariantCulture) + ".",
                parameterName);
        }

        if (fragment.FragmentIndex >= fragment.FragmentCount)
        {
            throw new ArgumentException(
                "Fragment index " + fragment.FragmentIndex.ToString(CultureInfo.InvariantCulture)
                    + " is not smaller than the count " + fragment.FragmentCount.ToString(CultureInfo.InvariantCulture) + ".",
                parameterName);
        }

        if (fragment.Payload.Length > options.MaxFragmentPayloadBytes)
        {
            throw new ArgumentException(
                "The fragment payload exceeds the " + options.MaxFragmentPayloadBytes.ToString(CultureInfo.InvariantCulture)
                    + "-byte limit.",
                parameterName);
        }
    }

    private static SnapshotFragmentReadResult Failure(SnapshotErrorCode code, string detail)
    {
        return new SnapshotFragmentReadResult(false, default, new SnapshotError(code, detail));
    }
}
