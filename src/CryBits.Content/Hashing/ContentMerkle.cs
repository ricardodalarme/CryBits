using CryBits.Core.Hashing;

namespace CryBits.Content.Format.Hashing;

/// <summary>
/// Computes the Merkle root that seals a bundle's section table.
/// </summary>
/// <remarks>
/// <para>
/// The root is the SHA-256 digest of the concatenation of every section's 32-byte uncompressed
/// content hash, in ascending section id order. Because the section table is sorted and each entry
/// carries exactly 32 hash bytes, the concatenation is unambiguous: reordering sections, dropping
/// one, or editing one hash produces a different root.
/// </para>
/// <para>
/// A bundle with no sections hashes the empty byte sequence, which is well defined. The computation
/// is a pure function of its input: it never reads a clock, a path, or any ambient state.
/// </para>
/// </remarks>
public static class ContentMerkle
{
    /// <summary>Computes the Merkle root of an ordered sequence of section hashes.</summary>
    /// <param name="sectionHashes">The section hashes in ascending section id order.</param>
    /// <returns>The SHA-256 digest of the concatenated <paramref name="sectionHashes"/> bytes.</returns>
    public static ContentHash Compute(ReadOnlySpan<ContentHash> sectionHashes)
    {
        if (sectionHashes.IsEmpty)
        {
            return ComputeDigest(ReadOnlySpan<byte>.Empty);
        }

        var digests = new byte[sectionHashes.Length * ContentHash.Size];
        for (var i = 0; i < sectionHashes.Length; i++)
        {
            sectionHashes[i].WriteTo(digests.AsSpan(i * ContentHash.Size, ContentHash.Size));
        }

        return ComputeDigest(digests);
    }

    /// <summary>Computes the Merkle root of already concatenated 32-byte section hashes.</summary>
    /// <param name="concatenatedDigests">
    /// The section hashes exactly as they appear in the section table, in ascending section id order.
    /// </param>
    /// <returns>The SHA-256 digest of <paramref name="concatenatedDigests"/>.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="concatenatedDigests"/> is not a whole number of 32-byte hashes.
    /// </exception>
    public static ContentHash ComputeDigest(ReadOnlySpan<byte> concatenatedDigests)
    {
        if (concatenatedDigests.Length % ContentHash.Size != 0)
        {
            throw new ArgumentException(
                $"A Merkle input must be a multiple of {ContentHash.Size} bytes.",
                nameof(concatenatedDigests));
        }

        return ContentHash.From(concatenatedDigests);
    }
}
