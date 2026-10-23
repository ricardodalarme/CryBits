using System.Collections.Immutable;
using CryBits.Content.Format.Serialization;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Format.Bundles;

/// <summary>
/// An immutable, self-describing content artifact: one revision of the whole content catalog.
/// </summary>
/// <remarks>
/// <para>
/// The bundle is the runtime artifact produced by the content compiler. It carries the revision it
/// belongs to, the schema it was compiled against, and the ordered section payloads. Serialization
/// is handled by <see cref="ContentBundleWriter"/> and the bundle reader; this type deliberately
/// holds no file I/O, no buffering, and no mutable state.
/// </para>
/// <para>
/// The constructor rejects duplicate section ids and payloads above the format limit, because both
/// would produce an artifact the writer cannot serialize. Ordering is a writer concern: sections may
/// be supplied in any order and the writer sorts them.
/// </para>
/// </remarks>
public sealed class ContentBundle
{
    private readonly ImmutableArray<ContentSection> _sections;

    /// <summary>Creates a bundle from its revision, schema identity, and sections.</summary>
    /// <param name="revision">The published revision the sections belong to.</param>
    /// <param name="schemaHash">The identity of the content schema the sections were compiled against.</param>
    /// <param name="sections">The section payloads. Duplicate ids are rejected.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="sections"/> is the default (uninitialized) array, holds more than
    /// <see cref="ushort.MaxValue"/> entries, repeats a section id, or carries a payload larger than
    /// <see cref="ContentBundleFormat.MaxSectionPayloadLength"/>.
    /// </exception>
    public ContentBundle(
        ContentRevision revision,
        ContentHash schemaHash,
        ImmutableArray<ContentSection> sections)
    {
        if (sections.IsDefault)
        {
            throw new ArgumentException("The section collection must be initialized.", nameof(sections));
        }

        if (sections.Length > ushort.MaxValue)
        {
            throw new ArgumentException(
                $"A bundle holds at most {ushort.MaxValue} sections.",
                nameof(sections));
        }

        var seen = new HashSet<ushort>(sections.Length);
        foreach (var section in sections)
        {
            if (!seen.Add((ushort)section.Id))
            {
                throw new ArgumentException(
                    $"The bundle repeats content section id {(ushort)section.Id}.",
                    nameof(sections));
            }

            if (section.Payload.Length > ContentBundleFormat.MaxSectionPayloadLength)
            {
                throw new ArgumentException(
                    $"Content section {(ushort)section.Id} exceeds the maximum payload length of " +
                    $"{ContentBundleFormat.MaxSectionPayloadLength} bytes.",
                    nameof(sections));
            }
        }

        Revision = revision;
        SchemaHash = schemaHash;
        _sections = sections;
    }

    /// <summary>An empty bundle: the empty revision, the empty schema identity, and no sections.</summary>
    /// <remarks>
    /// A bundle with no sections is valid and serializes to a header, an empty section table, and a
    /// footer. It is useful for tests and for the initial state of a content store.
    /// </remarks>
    public static ContentBundle Empty { get; } =
        new(ContentRevision.Empty, ContentHash.Empty, ImmutableArray<ContentSection>.Empty);

    /// <summary>The published revision the sections belong to.</summary>
    public ContentRevision Revision { get; }

    /// <summary>The identity of the content schema the sections were compiled against.</summary>
    public ContentHash SchemaHash { get; }

    /// <summary>The section payloads in the order they were supplied.</summary>
    /// <remarks>The writer sorts a copy by <see cref="ContentSection.Id"/>; this property is not sorted.</remarks>
    public ImmutableArray<ContentSection> Sections => _sections;
}
