using System.Buffers;
using CryBits.Content.Format.Serialization;

namespace CryBits.Content.Format.Bundles;

/// <summary>
/// Serializes a <see cref="ContentBundle"/> into the deterministic bundle byte format.
/// </summary>
/// <remarks>
/// <para>
/// The writer is a pure function of the bundle: it sorts sections by id, compresses payloads above the
/// format threshold, computes the per-section hash and the Merkle root, and emits header, section
/// table, payloads, and footer with no padding. Writing the same bundle twice, in any process and on
/// any platform, produces identical bytes.
/// </para>
/// <para>
/// Three overloads are provided so callers can write into an owned array, a pooled buffer, or a
/// stream. All of them share one layout plan, so their output is identical.
/// </para>
/// </remarks>
public static class ContentBundleWriter
{
    /// <summary>Serializes a bundle into a new array.</summary>
    /// <param name="bundle">The bundle to serialize.</param>
    /// <returns>The exact bundle bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The bundle repeats a section id or holds a payload that exceeds the format limits.
    /// </exception>
    public static byte[] Write(ContentBundle bundle)
    {
        var plan = ContentBundlePlan.Create(bundle);
        var buffer = new byte[plan.Length];
        plan.WriteTo(buffer);
        return buffer;
    }

    /// <summary>Serializes a bundle into a caller-owned buffer writer.</summary>
    /// <param name="bundle">The bundle to serialize.</param>
    /// <param name="writer">The destination buffer writer. Exactly the bundle length is advanced.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="bundle"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The bundle repeats a section id or holds a payload that exceeds the format limits.
    /// </exception>
    public static void Write(ContentBundle bundle, IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        var plan = ContentBundlePlan.Create(bundle);
        var span = writer.GetSpan(plan.Length);
        plan.WriteTo(span[..plan.Length]);
        writer.Advance(plan.Length);
    }

    /// <summary>Serializes a bundle into a stream.</summary>
    /// <param name="bundle">The bundle to serialize.</param>
    /// <param name="stream">The destination stream. It is not closed or flushed by this method.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="bundle"/> or <paramref name="stream"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The bundle repeats a section id or holds a payload that exceeds the format limits.
    /// </exception>
    /// <remarks>
    /// The serialized bytes are staged in a pooled buffer so a non-seekable stream still receives a
    /// single, complete write.
    /// </remarks>
    public static void Write(ContentBundle bundle, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var plan = ContentBundlePlan.Create(bundle);
        var buffer = ArrayPool<byte>.Shared.Rent(plan.Length);
        try
        {
            var span = buffer.AsSpan(0, plan.Length);
            plan.WriteTo(span);
            stream.Write(span);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
