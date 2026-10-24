using CryBits.Content.Catalogs;
using CryBits.Content.Compiler;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Content.Tests.Validation;
using CryBits.Content.Workspace;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Publishing;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Workspace;

/// <summary>Deterministic fixtures and helpers shared by the workspace tests.</summary>
internal static class WorkspaceTestData
{
    /// <summary>The revision of the fixture base snapshot.</summary>
    public static readonly ContentRevision BaseRevision = ValidationTestData.Revision;

    /// <summary>The revision a test candidate is compiled under.</summary>
    public static readonly ContentRevision CandidateRevision =
        new(Guid.Parse("d0d0d0d0-d0d0-d0d0-d0d0-d0d0d0d0d0d0"));

    /// <summary>A published revision that is newer than the fixture base.</summary>
    public static readonly ContentRevision RemoteRevision =
        new(Guid.Parse("e0e0e0e0-e0e0-e0e0-e0e0-e0e0e0e0e0e0"));

    /// <summary>The identity of an item the workspace fixtures add.</summary>
    public static readonly ContentId<ItemDefinition> NewItemId =
        new(Guid.Parse("22222222-0000-0000-0000-0000000000aa"));

    /// <summary>The identity of a UI document the workspace fixtures add.</summary>
    public static readonly UiDocumentId UiDocumentId =
        new(Guid.Parse("99999999-0000-0000-0000-0000000000aa"));

    /// <summary>The chunk coordinate shared by the fixture maps.</summary>
    public static readonly ChunkCoord ChunkCoord = new(0, 0);

    /// <summary>The first fixture map identity.</summary>
    public static MapId FirstMapId => ValidationTestData.FirstMapId;

    /// <summary>A localization key no fixture locale defines.</summary>
    public static readonly LocalizationKey MissingKey = new("item.missing.name");

    /// <summary>Creates a validation-clean base snapshot.</summary>
    /// <returns>The fixture snapshot.</returns>
    public static ContentSnapshot Snapshot() => ValidationTestData.CreateSnapshot();

    /// <summary>Opens an empty workspace over the fixture snapshot.</summary>
    /// <returns>The workspace.</returns>
    public static ContentWorkspace Open() => ContentWorkspace.Open(Snapshot());

    /// <summary>Creates a non-empty tile value using a defined palette entry.</summary>
    /// <param name="SourceX">The horizontal source offset, which distinguishes tiles.</param>
    /// <returns>The tile.</returns>
    public static MapTile Tile(byte SourceX = 1) =>
        new(0, SourceX, 0, TileFlags.None);

    /// <summary>Creates a tile that selects an arbitrary palette index.</summary>
    /// <param name="AssetIndex">The palette index of the tile.</param>
    /// <returns>The tile.</returns>
    public static MapTile PaletteTile(ushort AssetIndex) =>
        new(AssetIndex, 0, 0, TileFlags.None);

    /// <summary>Creates a new, otherwise valid item definition.</summary>
    /// <param name="name">The name localization key.</param>
    /// <returns>The item definition.</returns>
    public static ItemDefinition NewItem(LocalizationKey? name = null) =>
        ValidationTestData.CreateItem() with
        {
            Id = NewItemId,
            Name = name ?? new LocalizationKey("item.workspace.name"),
        };

    /// <summary>Creates a rule set from the defaults with a different loot limit.</summary>
    /// <param name="perMille">The loot multiplier per mille.</param>
    /// <returns>An initialized and valid rule set.</returns>
    public static GameRules Rules(int perMille) =>
        GameRules.Default with { Loot = new LootRules(perMille) };

    /// <summary>Creates a UI document.</summary>
    /// <param name="payload">The canonical payload.</param>
    /// <returns>The UI document.</returns>
    public static UiDocument UiDocument(string payload) =>
        new(UiDocumentId, [.. System.Text.Encoding.UTF8.GetBytes(payload)]);

    /// <summary>A recording <see cref="ICandidateCompiler"/> that never touches a file.</summary>
    internal sealed class RecordingCandidateCompiler : ICandidateCompiler
    {
        /// <summary>The number of compile calls.</summary>
        public int Calls { get; private set; }

        /// <summary>The draft supplied by the last call.</summary>
        public ContentSnapshot? Draft { get; private set; }

        /// <summary>The revision supplied by the last call.</summary>
        public ContentRevision Revision { get; private set; }

        /// <inheritdoc />
        public ContentCompileResult Compile(ContentSnapshot draft, ContentRevision revision)
        {
            Calls++;
            Draft = draft;
            Revision = revision;

            return new ContentCompileResult(
                true,
                revision,
                Hash(draft, revision),
                ContentSchemaIdentity.Compute(draft.SchemaVersion),
                [],
                null);
        }

        /// <summary>Computes a deterministic hash for one draft.</summary>
        /// <param name="draft">The draft snapshot.</param>
        /// <param name="revision">The candidate revision.</param>
        /// <returns>The hash.</returns>
        public static ContentHash Hash(ContentSnapshot draft, ContentRevision revision) =>
            ContentHash.FromUtf8(
                FormattableString.Invariant(
                    $"{draft.Definitions.Items.Count}|{draft.Definitions.Npcs.Count}|{draft.Maps.Count}|{draft.Localization.SortedLocales.Length}|{revision.Value:D}"));
    }
}
