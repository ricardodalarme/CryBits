using CryBits.Content.Bundles;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Reading;

/// <summary>
/// Decodes a serialized content bundle into a <see cref="ContentSnapshot"/> and its side catalogs.
/// </summary>
/// <remarks>
/// <para>
/// This is the runtime counterpart of the content compiler: it reads every section the compiler writes
/// — metadata, definitions, maps with chunk payloads, rules, localization, UI documents, and the asset
/// index — and rebuilds the same immutable model the compiler validated. It performs no file or network
/// I/O, reads only the caller's buffer, and never mutates a live catalog.
/// </para>
/// <para>
/// The input is untrusted. The container is verified first by <see cref="ContentBundleReader"/> (magic,
/// version, table, per-section digest, and Merkle root); the decoded metadata must then agree with the
/// expected schema identity and with the decoded catalogs. Every later failure is reported as a
/// structured <see cref="ContentSnapshotReadError"/>: truncation, a bad section magic or version, a
/// count that cannot fit, an unknown enum value, a duplicate identity, an inconsistent chunk manifest,
/// or a non-canonical order. Only a programming error, such as a <see langword="null"/> argument,
/// throws.
/// </para>
/// <para>
/// Allocation is bounded by the bundle's own declared counts, which are checked against the bytes left
/// before a collection is reserved.
/// </para>
/// </remarks>
public static class ContentBundleSnapshotReader
{
    private static readonly ContentSectionId[] RequiredSections =
    [
        ContentSectionId.Assets,
        ContentSectionId.Definitions,
        ContentSectionId.Maps,
        ContentSectionId.Rules,
        ContentSectionId.Localization,
        ContentSectionId.UiDocuments,
        ContentSectionId.Metadata,
    ];

    /// <summary>Decodes a bundle.</summary>
    /// <param name="bundle">The complete bundle bytes, exactly as the content service stored them.</param>
    /// <param name="expectedSchemaHash">The schema identity this runtime supports.</param>
    /// <param name="expectedRevision">
    /// The revision the caller intends to activate, or <see cref="ContentRevision.Empty"/> to accept the
    /// revision the bundle declares.
    /// </param>
    /// <param name="effects">
    /// The effect registry the bundle was compiled against, or <see langword="null"/> for
    /// <see cref="ContentVocabulary.BuiltIn"/>.
    /// </param>
    /// <returns>The decoded snapshot, or the first structured failure.</returns>
    public static ContentSnapshotReadResult Read(
        ReadOnlySpan<byte> bundle,
        ContentHash expectedSchemaHash,
        ContentRevision expectedRevision = default,
        ContentVocabulary? effects = null
    )
    {
        var bundleHash = ContentHash.From(bundle);

        var container = ContentBundleReader.Read(bundle, expectedSchemaHash);
        if (!container.Success)
        {
            var containerError = container.Error!.Value;
            return ContentSnapshotReadResult.Fail(
                new ContentSnapshotReadError(
                    ContentSnapshotReadErrorCode.BundleInvalid,
                    containerError.Message,
                    null,
                    containerError.Offset is { } offset && offset <= int.MaxValue ? (int)offset : null
                )
            );
        }

        var parsed = container.Bundle!;
        if (!expectedRevision.IsEmpty && parsed.Revision != expectedRevision)
        {
            return ContentSnapshotReadResult.Fail(
                new ContentSnapshotReadError(
                    ContentSnapshotReadErrorCode.RevisionMismatch,
                    FormattableString.Invariant(
                        $"The bundle revision '{parsed.Revision.Value:D}' is not the expected revision '{expectedRevision.Value:D}'."
                    )
                )
            );
        }

        var sections = new Dictionary<ContentSectionId, ContentSection>(RequiredSections.Length);
        foreach (var section in parsed.Sections)
        {
            sections[(ContentSectionId)(ushort)section.Id] = section;
        }

        foreach (var required in RequiredSections)
        {
            if (!sections.ContainsKey(required))
            {
                return ContentSnapshotReadResult.Fail(
                    new ContentSnapshotReadError(
                        ContentSnapshotReadErrorCode.MissingSection,
                        FormattableString.Invariant($"The bundle carries no '{required}' section."),
                        required
                    )
                );
            }
        }

        var current = ContentSectionId.Metadata;
        try
        {
            var metadata = MetadataSectionReader.Read(Payload(sections, ContentSectionId.Metadata));
            if (
                metadata.SchemaVersion <= 0
                || ContentSchemaIdentity.Compute(new ContentSchemaVersion(metadata.SchemaVersion)) != expectedSchemaHash
            )
            {
                return ContentSnapshotReadResult.Fail(
                    new ContentSnapshotReadError(
                        ContentSnapshotReadErrorCode.MetadataMismatch,
                        FormattableString.Invariant(
                            $"The bundle records content schema version {metadata.SchemaVersion}, which is not the expected schema."
                        ),
                        ContentSectionId.Metadata
                    )
                );
            }

            if (metadata.ErrorCount != 0)
            {
                return ContentSnapshotReadResult.Fail(
                    new ContentSnapshotReadError(
                        ContentSnapshotReadErrorCode.MetadataMismatch,
                        FormattableString.Invariant(
                            $"The bundle records {metadata.ErrorCount} compile error(s) and cannot be activated."
                        ),
                        ContentSectionId.Metadata
                    )
                );
            }

            current = ContentSectionId.Assets;
            var assets = AssetIndexSectionReader.Read(Payload(sections, current));

            current = ContentSectionId.Definitions;
            var definitions = DefinitionSectionReader.Read(
                Payload(sections, current),
                effects ?? ContentVocabulary.BuiltIn
            );

            if (sections.ContainsKey(ContentSectionId.ModuleDefinitions))
            {
                current = ContentSectionId.ModuleDefinitions;
                definitions = definitions with
                {
                    ModuleDocuments = ModuleDefinitionsSectionReader.Read(Payload(sections, current)),
                };
            }

            current = ContentSectionId.Maps;
            var maps = MapSection.Read(Payload(sections, current), effects ?? ContentVocabulary.BuiltIn);

            current = ContentSectionId.Rules;
            var rules = RulesSectionReader.Read(Payload(sections, current));

            current = ContentSectionId.Localization;
            var localization = LocalizationSectionReader.Read(Payload(sections, current));

            current = ContentSectionId.UiDocuments;
            var uiDocuments = UiDocumentsSectionReader.Read(Payload(sections, current));

            var mismatch = MetadataMismatch(
                metadata,
                definitions.Classes.Count,
                definitions.Items.Count,
                definitions.Npcs.Count,
                definitions.Shops.Count,
                definitions.Tilesets.Count,
                maps.Count,
                assets.Count,
                localization.Locales.Count,
                uiDocuments.Length
            );
            if (mismatch is not null)
            {
                return ContentSnapshotReadResult.Fail(
                    new ContentSnapshotReadError(
                        ContentSnapshotReadErrorCode.MetadataMismatch,
                        mismatch,
                        ContentSectionId.Metadata
                    )
                );
            }

            var snapshot = new ContentSnapshot(
                parsed.Revision,
                new ContentSchemaVersion(metadata.SchemaVersion),
                definitions,
                maps,
                assets,
                rules,
                localization
            );

            return ContentSnapshotReadResult.Ok(snapshot, expectedSchemaHash, bundleHash, uiDocuments, metadata);
        }
        catch (SectionDecodeException exception)
        {
            return ContentSnapshotReadResult.Fail(
                new ContentSnapshotReadError(
                    ContentSnapshotReadErrorCode.MalformedSection,
                    exception.Message,
                    current,
                    exception.Offset
                )
            );
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A section can only fail a model constructor (an argument out of range, a duplicate key, or
            // an overflow while reading a declared count). That is malformed input at this boundary, not
            // a caller error, so it becomes a structured failure with the section that produced it.
            return ContentSnapshotReadResult.Fail(
                new ContentSnapshotReadError(ContentSnapshotReadErrorCode.MalformedSection, exception.Message, current)
            );
        }
    }

    private static ReadOnlySpan<byte> Payload(
        Dictionary<ContentSectionId, ContentSection> sections,
        ContentSectionId id
    ) => sections[id].Payload.Span;

    private static string? MetadataMismatch(
        ContentBundleMetadata metadata,
        int classes,
        int items,
        int npcs,
        int shops,
        int tilesets,
        int maps,
        int assets,
        int locales,
        int uiDocuments
    )
    {
        if (metadata.ClassCount != classes)
        {
            return $"The metadata records {metadata.ClassCount} classes but the definitions section holds {classes}.";
        }

        if (metadata.ItemCount != items)
        {
            return $"The metadata records {metadata.ItemCount} items but the definitions section holds {items}.";
        }

        if (metadata.NpcCount != npcs)
        {
            return $"The metadata records {metadata.NpcCount} npcs but the definitions section holds {npcs}.";
        }

        if (metadata.ShopCount != shops)
        {
            return $"The metadata records {metadata.ShopCount} shops but the definitions section holds {shops}.";
        }

        if (metadata.TilesetCount != tilesets)
        {
            return $"The metadata records {metadata.TilesetCount} tilesets but the definitions section holds {tilesets}.";
        }

        if (metadata.MapCount != maps)
        {
            return $"The metadata records {metadata.MapCount} maps but the maps section holds {maps}.";
        }

        if (metadata.AssetCount != assets)
        {
            return $"The metadata records {metadata.AssetCount} assets but the assets section holds {assets}.";
        }

        if (metadata.LocaleCount != locales)
        {
            return $"The metadata records {metadata.LocaleCount} locales but the localization section holds {locales}.";
        }

        if (metadata.UiDocumentCount != uiDocuments)
        {
            return $"The metadata records {metadata.UiDocumentCount} UI documents but the section holds {uiDocuments}.";
        }

        return null;
    }
}
