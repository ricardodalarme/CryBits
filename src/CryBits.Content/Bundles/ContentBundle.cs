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
/// The constructor validates and canonicalizes once, so every downstream consumer can rely on the
/// result: sections are sorted ascending by <see cref="ContentSection.Id"/>, ids are unique, no
/// payload exceeds <see cref="ContentBundleFormat.MaxSectionPayloadLength"/>, and a bundle that has
/// sections carries a real revision. Callers may supply the sections in any order.
/// </para>
/// </remarks>
public sealed class ContentBundle
{
    private readonly ImmutableArray<ContentSection> _sections;

    /// <summary>Creates a bundle from its revision, schema identity, and sections.</summary>
    /// <param name="revision">
    /// The published revision the sections belong to. It must not be
    /// <see cref="ContentRevision.Empty"/> unless the bundle has no sections.
    /// </param>
    /// <param name="schemaHash">The identity of the content schema the sections were compiled against.</param>
    /// <param name="sections">
    /// The section payloads, in any order. Duplicate ids are rejected and the stored order is
    /// ascending by id.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="sections"/> is the default (uninitialized) array, holds more than
    /// <see cref="ushort.MaxValue"/> entries, repeats a section id, carries a payload larger than
    /// <see cref="ContentBundleFormat.MaxSectionPayloadLength"/>, or pairs
    /// <see cref="ContentRevision.Empty"/> with one or more sections.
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

        if (revision.IsEmpty && !sections.IsEmpty)
        {
            throw new ArgumentException(
                "A bundle with sections must carry a non-empty content revision.",
                nameof(revision));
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
        _sections = sections.IsEmpty ? sections : Sort(sections);
    }

    /// <summary>An empty bundle: the empty revision, the empty schema identity, and no sections.</summary>
    /// <remarks>
    /// A bundle with no sections is valid and serializes to a header, an empty section table, and a
    /// footer. It is useful for tests and for the initial state of a content store. It is the only
    /// bundle allowed to carry <see cref="ContentRevision.Empty"/>.
    /// </remarks>
    public static ContentBundle Empty { get; } =
        new(ContentRevision.Empty, ContentHash.Empty, ImmutableArray<ContentSection>.Empty);

    /// <summary>The published revision the sections belong to.</summary>
    public ContentRevision Revision { get; }

    /// <summary>The identity of the content schema the sections were compiled against.</summary>
    public ContentHash SchemaHash { get; }

    /// <summary>The section payloads, sorted ascending by <see cref="ContentSection.Id"/>.</summary>
    /// <remarks>
    /// The order is canonical and validated by the constructor, so the writer can lay the sections
    /// out in this order without sorting or re-checking them.
    /// </remarks>
    public ImmutableArray<ContentSection> Sections => _sections;

    /// <summary>Returns a copy of <paramref name="sections"/> sorted ascending by id.</summary>
    /// <param name="sections">The validated sections, in any order.</param>
    /// <returns>The canonical, id-sorted section array.</returns>
    private static ImmutableArray<ContentSection> Sort(ImmutableArray<ContentSection> sections)
    {
        var builder = sections.ToBuilder();
        builder.Sort(static (left, right) => ((ushort)left.Id).CompareTo((ushort)right.Id));
        return builder.ToImmutable();
    }
}
