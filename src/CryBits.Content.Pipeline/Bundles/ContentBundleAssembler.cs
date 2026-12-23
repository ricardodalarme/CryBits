using CryBits.Content.Serialization;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Assets;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Maps;
using CryBits.Content.Pipeline.Validation;
using CryBits.Content.Bundles;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Bundles;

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
    /// <param name="effects">The effect registry used to encode definitions.</param>
    /// <returns>The serialized bundle bytes.</returns>
    internal static byte[] Assemble(
        SnapshotCompilation compilation,
        AssetSection assets,
        LoadedAuthoring authoring,
        ContentHash schemaHash,
        int errorCount,
        int warningCount,
        EffectRegistry? effects = null)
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
            warningCount);

        var assetPayload = AssetSectionCodec.Write(assets);
        if (assetPayload.Length > ContentBundleFormat.MaxSectionPayloadLength)
        {
            // Realistic atlases can approach the 64 MiB single-section cap for very large projects.
            // The compiler refuses the bundle with a measured diagnostic instead of letting the format
            // constructor throw an opaque argument error. Raising the cap is a format event for W2-E.
            throw new BundleSectionTooLargeException(
                "assets",
                assetPayload.Length,
                ContentBundleFormat.MaxSectionPayloadLength);
        }

        var sections = ImmutableArray.CreateBuilder<ContentSection>(8);
        ContentSection[] required =
        [
            new ContentSection(
                ContentSectionId.Assets,
                1,
                assetPayload,
                false),
            new ContentSection(
                ContentSectionId.Definitions,
                2,
                ContentSectionWriters.WriteDefinitions(
                    snapshot.Definitions,
                    effects ?? EffectRegistry.BuiltIn),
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
                false),
        ];
        sections.AddRange(required);
        if (!authoring.UiFiles.IsEmpty)
        {
            sections.Add(new ContentSection(
                ContentSectionId.UiFiles,
                1,
                ContentSectionWriters.WriteUiFiles(authoring.UiFiles),
                false));
        }

        // Written whenever modules add definition types, even with no file of them, so a game folder's
        // leftover definition files are never read instead.
        if (snapshot.Definitions.ModuleDocuments is { } documents)
        {
            sections.Add(new ContentSection(
                ContentSectionId.ModuleDefinitions,
                1,
                ContentSectionWriters.WriteModuleDefinitions(documents),
                false));
        }

        var bundle = new ContentBundle(snapshot.Revision, schemaHash, sections.ToImmutable());
        return ContentBundleWriter.Write(bundle);
    }
}

/// <summary>
/// A section payload exceeds the fixed bundle section cap.
/// </summary>
/// <remarks>
/// The compiler translates this into a measured <c>content.compile.bundle-failed</c> diagnostic. The
/// 64 MiB cap is a W2-E format constant; changing it is a deliberate bundle format event.
/// </remarks>
internal sealed class BundleSectionTooLargeException : Exception
{
    /// <summary>Creates the exception for one oversized section.</summary>
    /// <param name="sectionName">The section name.</param>
    /// <param name="length">The measured payload length.</param>
    /// <param name="limit">The format limit.</param>
    public BundleSectionTooLargeException(string sectionName, int length, int limit)
        : base($"The {sectionName} section exceeds the bundle format limit.")
    {
        SectionName = sectionName;
        Length = length;
        Limit = limit;
    }

    /// <summary>The section name.</summary>
    public string SectionName { get; }

    /// <summary>The measured payload length in bytes.</summary>
    public int Length { get; }

    /// <summary>The format limit in bytes.</summary>
    public int Limit { get; }
}
