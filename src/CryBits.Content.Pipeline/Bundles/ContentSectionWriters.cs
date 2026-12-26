using CryBits.Content.Reading;
using CryBits.Content.Serialization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Bundles;

/// <summary>
/// Encodes the definitions, rules, localization, UI, metadata, and maps sections.
/// </summary>
/// <remarks>
/// <para>
/// Every section is a compiler-owned binary container with a magic, a version, and fixed field order.
/// Collections are written in the canonical order of the content model — definitions and maps by
/// identity, localization by locale then key, UI documents by identity, chunks by manifest order — so
/// two compiles of one snapshot produce identical payloads.
/// </para>
/// <para>
/// No section stores a path, timestamp, machine name, or culture-dependent text. Display text appears
/// only as the authored localization value it is.
/// </para>
/// </remarks>
internal static class ContentSectionWriters
{
    private const uint DefinitionsMagic = 0x46454443; // "CDEF"
    private const uint LocalizationMagic = 0x434F4C43; // "CLOC"
    private const uint UiMagic = 0x44495543; // "CUID"
    private const uint UiFilesMagic = 0x46495543; // "CUIF"
    private const uint MetadataMagic = 0x54454D43; // "CMET"

    /// <summary>Writes the definitions section: a header, then the records as JSON.</summary>
    internal static byte[] WriteDefinitions(DefinitionSet definitions, ContentVocabulary? effects = null)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        var output = new ArrayBufferWriter<byte>(64 * 1024);
        BinaryPrimitives.WriteUInt32LittleEndian(output.GetSpan(4), DefinitionsMagic);
        output.Advance(4);
        BinaryPrimitives.WriteUInt16LittleEndian(output.GetSpan(2), 9);
        output.Advance(2);
        BinaryPrimitives.WriteUInt16LittleEndian(output.GetSpan(2), 0);
        output.Advance(2);
        DefinitionSetJson.Write(output, definitions, effects);
        return output.WrittenSpan.ToArray();
    }

    /// <summary>Encodes the game rules section.</summary>
    /// <param name="rules">The rule set.</param>
    /// <returns>The canonical payload.</returns>
    internal static byte[] WriteRules(GameRules rules) => RulesJson.WriteBytes(rules);

    /// <summary>Encodes the localization section.</summary>
    /// <param name="localization">The localization set.</param>
    /// <returns>The canonical payload.</returns>
    internal static byte[] WriteLocalization(LocalizationSet localization)
    {
        ArgumentNullException.ThrowIfNull(localization);

        var writer = new SectionWriter(1024);
        writer.WriteUInt32(LocalizationMagic);
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);
        writer.WriteString(localization.FallbackLocale);
        writer.WriteUInt32(checked((uint)localization.SortedLocales.Length));

        foreach (var locale in localization.SortedLocales)
        {
            var catalog = localization.Locales[locale];
            writer.WriteString(locale);
            writer.WriteUInt32(checked((uint)catalog.Count));
            foreach (var entry in catalog.EntriesSortedByKey)
            {
                writer.WriteString(entry.Key.Value);
                writer.WriteString(entry.Value);
            }
        }

        return writer.ToArray();
    }

    /// <summary>Encodes the UI documents section.</summary>
    /// <param name="documents">The canonical documents in identity order.</param>
    /// <returns>The canonical payload.</returns>
    internal static byte[] WriteUiDocuments(IEnumerable<Authoring.UiDocumentLoader.UiDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var ordered = new List<Authoring.UiDocumentLoader.UiDocument>(documents);
        ordered.Sort(static (left, right) => left.Id.CompareTo(right.Id));

        var writer = new SectionWriter(1024);
        writer.WriteUInt32(UiMagic);
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);
        writer.WriteUInt32(checked((uint)ordered.Count));
        foreach (var document in ordered)
        {
            writer.WriteGuid(document.Id);
            writer.WriteUInt32(checked((uint)document.Payload.Length));
            writer.WriteBytes(document.Payload);
        }

        return writer.ToArray();
    }

    /// <summary>Encodes the client-only Gum interface files section.</summary>
    /// <param name="files">The interface files, in any order.</param>
    /// <returns>The canonical payload with files in ascending path order.</returns>
    internal static byte[] WriteUiFiles(IEnumerable<Authoring.UiProjectLoader.UiFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var ordered = new List<Authoring.UiProjectLoader.UiFile>(files);
        ordered.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));

        var writer = new SectionWriter(4096);
        writer.WriteUInt32(UiFilesMagic);
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);
        writer.WriteUInt32(checked((uint)ordered.Count));
        foreach (var file in ordered)
        {
            writer.WriteString(file.Path);
            writer.WriteUInt32(checked((uint)file.Payload.Length));
            writer.WriteBytes(file.Payload);
        }

        return writer.ToArray();
    }

    /// <summary>Encodes the section that carries the definitions modules add.</summary>
    /// <param name="documents">The definitions, already in canonical order.</param>
    internal static byte[] WriteModuleDefinitions(ImmutableArray<ModuleDefinitionDocument> documents)
    {
        var writer = new SectionWriter(1024);
        writer.WriteUInt32(0x46444D43); // "CMDF"
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);
        writer.WriteUInt32(checked((uint)documents.Length));
        foreach (var document in documents)
        {
            writer.WriteString(document.Type);
            writer.WriteString(document.File);
            writer.WriteUInt32(checked((uint)document.Json.Length));
            writer.WriteBytes(document.Json.AsSpan());
        }

        return writer.ToArray();
    }

    /// <summary>Encodes the bundle metadata section.</summary>
    /// <param name="metadata">The metadata to encode.</param>
    /// <returns>The canonical payload.</returns>
    internal static byte[] WriteMetadata(BundleMetadata metadata)
    {
        var writer = new SectionWriter(256);
        writer.WriteUInt32(MetadataMagic);
        writer.WriteUInt16(1);
        writer.WriteUInt16(0);
        writer.WriteInt32(metadata.SchemaVersion);
        writer.WriteUInt16(checked((ushort)metadata.FormatVersion));
        writer.WriteUInt16(0);
        writer.WriteString(metadata.CompilerId);
        writer.WriteUInt32(checked((uint)metadata.ClassCount));
        writer.WriteUInt32(checked((uint)metadata.ItemCount));
        writer.WriteUInt32(checked((uint)metadata.NpcCount));
        writer.WriteUInt32(checked((uint)metadata.ShopCount));
        writer.WriteUInt32(checked((uint)metadata.TilesetCount));
        writer.WriteUInt32(checked((uint)metadata.MapCount));
        writer.WriteUInt32(checked((uint)metadata.AssetCount));
        writer.WriteUInt32(checked((uint)metadata.PageCount));
        writer.WriteUInt32(checked((uint)metadata.FontCount));
        writer.WriteUInt32(checked((uint)metadata.LocaleCount));
        writer.WriteUInt32(checked((uint)metadata.UiDocumentCount));
        writer.WriteUInt32(checked((uint)metadata.ErrorCount));
        writer.WriteUInt32(checked((uint)metadata.WarningCount));
        return writer.ToArray();
    }
}

/// <summary>The deterministic metadata recorded in a bundle.</summary>
/// <param name="SchemaVersion">The content schema version.</param>
/// <param name="FormatVersion">The content bundle format version.</param>
/// <param name="CompilerId">The stable compiler identifier.</param>
/// <param name="ClassCount">The number of classes.</param>
/// <param name="ItemCount">The number of items.</param>
/// <param name="NpcCount">The number of NPCs.</param>
/// <param name="ShopCount">The number of shops.</param>
/// <param name="TilesetCount">The number of tilesets.</param>
/// <param name="MapCount">The number of maps.</param>
/// <param name="AssetCount">The number of compiled assets.</param>
/// <param name="PageCount">The number of atlas pages.</param>
/// <param name="FontCount">The number of compiled fonts.</param>
/// <param name="LocaleCount">The number of locales.</param>
/// <param name="UiDocumentCount">The number of UI documents.</param>
/// <param name="ErrorCount">The number of error diagnostics.</param>
/// <param name="WarningCount">The number of deduplicated warning diagnostics.</param>
/// <remarks>
/// The metadata deliberately records no strict-mode flag: the bundle bytes are a function of the
/// authored content and the compiled assets only, so compiling the same workspace in strict and
/// non-strict mode cannot produce two different artifacts.
/// </remarks>
internal sealed record BundleMetadata(
    int SchemaVersion,
    int FormatVersion,
    string CompilerId,
    int ClassCount,
    int ItemCount,
    int NpcCount,
    int ShopCount,
    int TilesetCount,
    int MapCount,
    int AssetCount,
    int PageCount,
    int FontCount,
    int LocaleCount,
    int UiDocumentCount,
    int ErrorCount,
    int WarningCount);
