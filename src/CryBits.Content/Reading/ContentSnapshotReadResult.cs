using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Bundles;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Reading;

/// <summary>
/// The stable failure codes a runtime bundle decode can report.
/// </summary>
/// <remarks>
/// The codes are part of the runtime content API: a host maps them to health signals and metrics and
/// never switches on a message. They must never be renumbered. New codes are appended.
/// </remarks>
public enum ContentSnapshotReadErrorCode
{
    /// <summary>The bundle container is corrupt: magic, version, table, hash, or Merkle root.</summary>
    BundleInvalid = 0,

    /// <summary>A required content section is absent from the bundle.</summary>
    MissingSection = 1,

    /// <summary>A content section payload is truncated, not canonical, or carries an unknown value.</summary>
    MalformedSection = 2,

    /// <summary>The metadata section disagrees with the payloads or the expected schema.</summary>
    MetadataMismatch = 3,

    /// <summary>The expected content revision does not match the bundle revision.</summary>
    RevisionMismatch = 4,
}

/// <summary>
/// One structured failure produced while decoding a bundle into a runtime snapshot.
/// </summary>
/// <param name="Code">The stable failure code.</param>
/// <param name="Message">A human-readable description that never contains a secret or a peer address.</param>
/// <param name="Section">The section being decoded, or <see langword="null"/> for a container failure.</param>
/// <param name="Offset">The byte offset inside the section payload, or <see langword="null"/>.</param>
public readonly record struct ContentSnapshotReadError(
    ContentSnapshotReadErrorCode Code,
    string Message,
    ContentSectionId? Section = null,
    int? Offset = null);

/// <summary>
/// The deterministic metadata the compiler records in the bundle metadata section.
/// </summary>
/// <param name="SchemaVersion">The content model version the bundle was compiled against.</param>
/// <param name="FormatVersion">The bundle format version the compiler wrote.</param>
/// <param name="CompilerId">The stable compiler identifier.</param>
/// <param name="ClassCount">The number of compiled classes.</param>
/// <param name="ItemCount">The number of compiled items.</param>
/// <param name="NpcCount">The number of compiled NPCs.</param>
/// <param name="ShopCount">The number of compiled shops.</param>
/// <param name="TilesetCount">The number of compiled tilesets.</param>
/// <param name="MapCount">The number of published maps.</param>
/// <param name="AssetCount">The number of compiled assets.</param>
/// <param name="PageCount">The number of atlas pages.</param>
/// <param name="FontCount">The number of compiled fonts.</param>
/// <param name="LocaleCount">The number of localization locales.</param>
/// <param name="UiDocumentCount">The number of authored UI documents.</param>
/// <param name="ErrorCount">The number of error diagnostics at compile time.</param>
/// <param name="WarningCount">The number of deduplicated warning diagnostics at compile time.</param>
/// <remarks>
/// The metadata is informational. The decoded catalogs are the authority for runtime content; the
/// reader only uses the metadata to prove that the bundle is internally consistent.
/// </remarks>
public sealed record ContentBundleMetadata(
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

/// <summary>
/// One authored UI document carried by a bundle.
/// </summary>
/// <param name="Id">The stable document identity.</param>
/// <param name="Payload">The canonical UTF-8 JSON payload. The content model does not interpret it.</param>
/// <remarks>
/// UI documents are opaque to the simulation and to <see cref="ContentSnapshot"/>: only the UI stack
/// parses them. The reader therefore exposes them beside the snapshot instead of inventing a catalog.
/// </remarks>
public sealed record ContentUiDocument(Guid Id, ReadOnlyMemory<byte> Payload);

/// <summary>One file of the client-only Gum interface project carried by a bundle.</summary>
/// <param name="Path">The path relative to the interface project folder, with forward slashes.</param>
/// <param name="Payload">The exact file bytes.</param>
public sealed record ContentUiFile(string Path, ReadOnlyMemory<byte> Payload);

/// <summary>
/// The outcome of decoding a bundle into a runtime snapshot.
/// </summary>
/// <param name="Success">Whether the bundle decoded.</param>
/// <param name="Snapshot">The decoded snapshot when <paramref name="Success"/> is <see langword="true"/>.</param>
/// <param name="Revision">The bundle revision, or <see cref="ContentRevision.Empty"/> on failure.</param>
/// <param name="SchemaHash">The verified schema identity, or <see cref="ContentHash.Empty"/> on failure.</param>
/// <param name="BundleHash">The SHA-256 digest of the bundle bytes the caller supplied.</param>
/// <param name="UiDocuments">The authored UI documents, in ascending identity order.</param>
/// <param name="Metadata">The decoded metadata, when the bundle decoded.</param>
/// <param name="Error">The failure when <paramref name="Success"/> is <see langword="false"/>.</param>
/// <remarks>
/// Use <see cref="Ok"/> and <see cref="Fail"/> so the two states stay consistent. A decode never throws
/// for malformed input; only a programming error, such as a <see langword="null"/> argument, throws.
/// </remarks>
public readonly record struct ContentSnapshotReadResult(
    bool Success,
    ContentSnapshot? Snapshot,
    ContentRevision Revision,
    ContentHash SchemaHash,
    ContentHash BundleHash,
    ImmutableArray<ContentUiDocument> UiDocuments,
    ContentBundleMetadata? Metadata,
    ContentSnapshotReadError? Error)
{
    /// <summary>Builds a successful decode result.</summary>
    /// <param name="snapshot">The decoded snapshot.</param>
    /// <param name="schemaHash">The verified schema identity.</param>
    /// <param name="bundleHash">The digest of the decoded bundle bytes.</param>
    /// <param name="uiDocuments">The authored UI documents, as decoded.</param>
    /// <param name="metadata">The decoded metadata.</param>
    /// <returns>A successful result.</returns>
    public static ContentSnapshotReadResult Ok(
        ContentSnapshot snapshot,
        ContentHash schemaHash,
        ContentHash bundleHash,
        ImmutableArray<ContentUiDocument> uiDocuments,
        ContentBundleMetadata metadata) =>
        new(
            true,
            snapshot,
            snapshot.Revision,
            schemaHash,
            bundleHash,
            uiDocuments.IsDefault ? ImmutableArray<ContentUiDocument>.Empty : uiDocuments,
            metadata,
            null);

    /// <summary>Builds a failed decode result.</summary>
    /// <param name="error">The structured failure.</param>
    /// <returns>A failed result with no snapshot and no UI documents.</returns>
    public static ContentSnapshotReadResult Fail(ContentSnapshotReadError error) =>
        new(false, null, ContentRevision.Empty, ContentHash.Empty, ContentHash.Empty, [], null, error);

    /// <summary>Whether the decode produced no snapshot.</summary>
    public bool IsFailure => !Success;
}
