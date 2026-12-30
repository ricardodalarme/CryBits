using System.Globalization;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Client.Content;

/// <summary>
/// Builds the content-addressed locations of cached content.
/// </summary>
/// <remarks>
/// <para>
/// The layout is <c>content/&lt;revision&gt;/&lt;hash&gt;</c>, with the revision as a lowercase
/// hyphen-free GUID and the hash as lowercase SHA-256 hex. The same bytes therefore always live at the
/// same path, so a cache lookup is a lookup by content identity rather than by asset name, and an
/// interrupted download can never leave a half-written entry under a valid path.
/// </para>
/// <para>
/// The revision segment keeps two published revisions apart, which is what makes a revision switch a
/// pointer move instead of a rewrite: the previous revision stays readable for rollback while the new
/// one is staged beside it.
/// </para>
/// </remarks>
public static class ContentCachePaths
{
    /// <summary>The cache root segment.</summary>
    public const string Root = "content";

    /// <summary>Builds the relative path of one cached blob.</summary>
    /// <param name="revision">The revision the blob belongs to; must not be empty.</param>
    /// <param name="hash">The SHA-256 identity of the blob; must not be empty.</param>
    /// <returns>The relative path, using <c>/</c> separators on every platform.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="revision"/> or <paramref name="hash"/> is empty.
    /// </exception>
    public static string For(ContentRevision revision, ContentHash hash)
    {
        if (revision.IsEmpty)
        {
            throw new ArgumentException("A cache path needs a real content revision.", nameof(revision));
        }

        if (hash == ContentHash.Empty)
        {
            throw new ArgumentException("A cache path needs a real content hash.", nameof(hash));
        }

        return string.Create(CultureInfo.InvariantCulture, $"{Root}/{revision.Value:N}/{hash.ToHex()}");
    }
}
