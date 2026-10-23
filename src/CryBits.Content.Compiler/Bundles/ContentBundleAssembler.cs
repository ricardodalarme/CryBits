using CryBits.Content.Compiler.Assets;
using CryBits.Content.Compiler.Authoring;
using CryBits.Content.Compiler.Maps;
using CryBits.Content.Compiler.Validation;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Format.Serialization;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Compiler.Bundles;

/// <summary>
/// Assembles the compiled sections into one serialized content bundle.
/// </summary>
/// <remarks>
/// <para>
/// Every bundle carries all seven sections, even when a section is empty, so the bundle shape is a
/// function of the compiler build rather than of the content. The bundle constructor orders the
/// sections and the writer computes the per-section hashes and Merkle root; this assembler only
/// encodes payloads and supplies the revision and schema identity the caller owns.
/// </para>
/// <para>
/// The returned hash is the SHA-256 digest of the exact serialized bytes, which is the same identity a
/// content store or a client would compute after receiving the file.
/// </para>
/// </remarks>
internal static class ContentBundleAssembler
{
    /// <summary>The stable compiler identifier recorded in the metadata section.</summary>
    internal const string CompilerId = "crybits-content-compiler";

    /// <summary>Assembles and serializes one bundle.</summary>
    /// <param name="compilation">The validated snapshot and compiled maps.</param>
    /// <param name="assets">The compiled assets section.</param>
    /// <param name="authoring">The loaded authoring workspace.</param>
    /// <param name="schemaHash">The schema identity of the bundle.</param>
    /// <param name="errorCount">The number of error diagnostics.</param>
    /// <param name="warningCount">The number of warning diagnostics.</param>
    /// <param name="strict">Whether the compile ran in strict mode.</param>
    /// <returns>The serialized bundle bytes.</returns>
    internal static byte[] Assemble(
        SnapshotCompilation compilation,
        AssetSection assets,
        LoadedAuthoring authoring,
        ContentHash schemaHash,
        int errorCount,
        int warningCount,
        bool strict)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(authoring);

        var snapshot = compilation.Snapshot;
        var payloads = new Dictionary<MapId, ImmutableArray<CompiledMapChunk>>(compilation.Maps.Length);
        foreach (var map in compilation.Maps)
        {
            payloads.Add(map.Content.Definition.Id, map.Payloads);
        }

        var metadata = new BundleMetadata(
            snapshot.SchemaVersion.Value,
            ContentBundleFormat.CurrentVersion,
            CompilerId,
            snapshot.Definitions.Classes.Count,
            snapshot.Definitions.Items.Count,
            snapshot.Definitions.Npcs.Count,
            snapshot.Definitions.Shops.Count,
            snapshot.Definitions.Tilesets.Count,
            snapshot.Maps.Count,
            assets.Assets.Length,
            assets.Pages.Length,
            assets.Fonts.Length,
            snapshot.Localization.SortedLocales.Length,
            authoring.UiDocuments.Length,
            errorCount,
            warningCount,
            strict);

        var sections = ImmutableArray.Create(
            new ContentSection(
                ContentSectionId.Assets,
                1,
                AssetSectionCodec.Write(assets),
                false),
            new ContentSection(
                ContentSectionId.Definitions,
                1,
                ContentSectionWriters.WriteDefinitions(snapshot.Definitions),
                false),
            new ContentSection(
                ContentSectionId.Maps,
                1,
                ContentSectionWriters.WriteMaps(snapshot.Maps.All.ToArray(), payloads),
                false),
            new ContentSection(
                ContentSectionId.Rules,
                1,
                ContentSectionWriters.WriteRules(snapshot.Rules),
                false),
            new ContentSection(
                ContentSectionId.Localization,
                1,
                ContentSectionWriters.WriteLocalization(snapshot.Localization),
                false),
            new ContentSection(
                ContentSectionId.UiDocuments,
                1,
                ContentSectionWriters.WriteUiDocuments(authoring.UiDocuments),
                false),
            new ContentSection(
                ContentSectionId.Metadata,
                1,
                ContentSectionWriters.WriteMetadata(metadata),
                false));

        var bundle = new ContentBundle(snapshot.Revision, schemaHash, sections);
        return ContentBundleWriter.Write(bundle);
    }
}
