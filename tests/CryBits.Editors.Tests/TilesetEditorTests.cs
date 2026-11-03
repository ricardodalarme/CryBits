using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Workspace.Diffs;
using CryBits.Content.Workspace.Documents;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editors.Modules.Tilesets;
using CryBits.Editors.Services;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The Tilesets module: content-addressed import, atlas preview, tile-grid authoring, usage, and the
/// read-only manifest gap.
/// </summary>
public sealed class TilesetEditorTests
{
    [Fact]
    public void Import_RegistersThePayloadAndReportsTheManifestGap()
    {
        using var session = CreateSession(out var store, out _);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);
        byte[] bytes = AssetImportTests.Png(64, 32);

        ImportedAssetEntry? entry = module.Import("tiles.png", bytes);

        Assert.NotNull(entry);
        Assert.Equal(new ImageSize(64, 32), entry!.Size);
        Assert.Equal(ImageFileFormat.Png, entry.Format);
        Assert.True(store.Contains(entry.Descriptor.ContentHash));
        Assert.Equal(AssetImporter.IdentityFor(bytes), entry.Descriptor.Id);
        Assert.Contains("W2-G", entry.Status, StringComparison.Ordinal);
        Assert.Contains(module.Assets, asset => asset.Id == entry.Descriptor.Id);
        Assert.Contains("W2-G", module.ManifestGapNote, StringComparison.Ordinal);
    }

    [Fact]
    public void Import_IdenticalBytesProduceOneCandidate()
    {
        using var session = CreateSession(out var store, out _);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);
        byte[] bytes = AssetImportTests.Png(32, 32);

        ImportedAssetEntry? first = module.Import("first.png", bytes);
        ImportedAssetEntry? second = module.Import("second.png", bytes);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.Single(module.ImportedAssets);
        Assert.Equal(AssetImporter.IdentityFor(bytes), first!.Descriptor.Id);
    }

    [Fact]
    public void Import_RejectsAPivotOutsideTheImportedPage()
    {
        using var session = CreateSession(out var store, out _);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);
        module.PivotX = 999;

        ImportedAssetEntry? entry = module.Import("bad.png", AssetImportTests.Png(32, 32));

        Assert.Null(entry);
        Assert.Empty(module.ImportedAssets);
        Assert.Contains("pivot", module.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Import_DerivesAnimationFramesFromTheAuthoredGrid()
    {
        using var session = CreateSession(out var store, out _);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);
        module.ImportKind = AssetKind.Animation;
        module.GenerateFrames = true;
        module.FrameColumns = 2;
        module.FrameRows = 2;
        module.FrameDurationTicks = 4;

        ImportedAssetEntry? entry = module.Import("walk.png", AssetImportTests.Png(64, 64));

        Assert.NotNull(entry);
        Assert.Equal(4, entry!.Descriptor.Frames.Length);
        Assert.Equal(new AnimationFrame(0, 0, 32, 32, 4), entry.Descriptor.Frames[0]);
        Assert.Equal(new AnimationFrame(32, 32, 32, 32, 4), entry.Descriptor.Frames[3]);
    }

    [Fact]
    public void GenerateGrid_ThenApplyGrid_StagesATypedTilesetUpdate()
    {
        using var session = CreateSession(out var store, out _);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);
        module.SelectedTileset = module.Tilesets.Single(
            entry => entry.Id == EditorTestData.TilesetId.Value);

        Assert.Equal(new ImageSize(256, 256), module.PageSize);
        module.TileWidth = 32;
        module.TileHeight = 32;
        module.GenerateGrid();

        Assert.Equal(64, module.AtlasTiles.Count);
        Assert.Equal(0, module.AtlasTiles[0].Index);
        Assert.Empty(module.EditorDiagnostics);

        module.ApplyGrid();

        DocumentChange change = Assert.Single(session.Diff().Changes);
        Assert.Equal(ChangeKind.Modified, change.Kind);
        Assert.Equal(EditorTestData.TilesetId.Value, change.Path.Id);
        Assert.True(session.TryGetDraftSnapshot(out ContentSnapshot? draft));
        var tileset = draft!.Definitions.Tilesets.Get(EditorTestData.TilesetId);
        Assert.Equal(64, tileset.Tiles.Length);
        Assert.Equal(32, tileset.TileWidth);
        Assert.Empty(module.EditorDiagnostics);
    }

    [Fact]
    public void SelectingAnImportedAsset_MovesThePreviewPageToThatAsset()
    {
        using var session = CreateSession(out var store, out _);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);
        module.SelectedTileset = module.Tilesets.Single(
            entry => entry.Id == EditorTestData.TilesetId.Value);
        Assert.Equal(new ImageSize(256, 256), module.PageSize);

        ImportedAssetEntry entry = module.Import("page.png", AssetImportTests.Png(64, 32))!;

        Assert.Equal(entry.Descriptor.Id, module.SelectedAsset!.Id);
        Assert.Equal(new ImageSize(64, 32), module.PageSize);

        module.TileWidth = 32;
        module.TileHeight = 32;
        module.GenerateGrid();

        Assert.Equal(2, module.AtlasTiles.Count);
        Assert.Equal(new ImageSize(64, 32), module.PageSize);
    }

    [Fact]
    public void SelectingANonVisualAsset_ClearsThePageAndDisablesGridGeneration()
    {
        ContentSnapshot snapshot = EditorTestData.DefinitionBase();
        var soundId = new AssetId(Guid.Parse("99999999-0000-0000-0000-0000000000aa"));
        var assets = new AssetCatalog(
        [
            .. snapshot.Assets.Items,
            new AssetDescriptor(
                soundId,
                AssetKind.Sound,
                ContentHash.FromUtf8("sound"),
                0,
                0,
                0,
                0,
                0),
        ]);
        var withSound = new ContentSnapshot(
            snapshot.Revision,
            snapshot.SchemaVersion,
            snapshot.Definitions,
            snapshot.Maps,
            assets,
            snapshot.Rules,
            snapshot.Localization);
        var store = new EditorAssetPayloadStore();
        var gateway = new FakeContentServiceGateway { BaseSnapshot = withSound };
        using var session = new EditorWorkspaceSession(withSound, gateway, "test-editor", store);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);

        module.SelectAsset(soundId);

        Assert.Equal(ImageSize.Empty, module.PageSize);
        Assert.False(module.GenerateGridCommand.CanExecute(null));
        Assert.Equal("Select an asset or a tileset to preview its page.", module.PreviewStatus);
    }

    [Fact]
    public void Preview_ExplainsThatABaseRevisionPayloadIsNotDownloaded()
    {
        using var session = CreateSession(out var store, out _);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);
        module.SelectedTileset = module.Tilesets.Single(
            entry => entry.Id == EditorTestData.TilesetId.Value);

        Assert.Equal(new ImageSize(256, 256), module.PageSize);
        Assert.Null(module.PageBitmap);
        Assert.Contains("not downloaded", module.PreviewStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Select_RevealsTheTilesetDocument()
    {
        using var session = CreateSession(out var store, out _);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);

        bool selected = module.Select(
            DocumentPath.Definition(EditorTestData.TilesetId));

        Assert.True(selected);
        Assert.Equal(EditorTestData.TilesetId.Value, module.SelectedTileset!.Id);
    }

    [Fact]
    public void Usage_ShowsTheReferencingDocumentsAndBlocksRemoval()
    {
        using var session = CreateSession(out var store, out _);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);

        module.SelectAsset(EditorTestData.TextureId);
        Assert.NotNull(module.SelectedAsset);
        Assert.NotEmpty(module.Usages);
        Assert.Contains(AssetUsageKind.MapPalette, module.UsageKinds);
        Assert.Contains(AssetUsageKind.TilesetTexture, module.UsageKinds);

        module.RemoveSelectedAsset();

        Assert.Contains("blocked", module.Status, StringComparison.OrdinalIgnoreCase);
        Assert.False(session.HasChanges);
        Assert.Empty(session.Diff().Changes);
    }

    [Fact]
    public void Usage_ReportsTheManifestGapForAnUnreferencedOrphan()
    {
        using var session = CreateSession(out var store, out _);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);
        var orphan = new AssetId(Guid.Parse("99999999-0000-0000-0000-000000000001"));

        var index = AssetUsageIndex.Build(EditorTestData.DefinitionBase());
        AssetRemovalDecision decision = AssetRemovalPolicy.Evaluate(orphan, index);

        Assert.False(decision.CanRemove);
        Assert.False(decision.IsReferenced);
        Assert.Contains("W2-G", decision.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyGrid_RefusesOverlappingTiles()
    {
        ContentSnapshot snapshot = EditorTestData.DefinitionBase();
        var tileset = snapshot.Definitions.Tilesets.Get(EditorTestData.TilesetId);
        var overlapping = tileset with
        {
            Tiles =
            [
                new CryBits.Content.Definitions.TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
                new CryBits.Content.Definitions.TilesetTile(1, 16, 16, 32, 32, false, TileFlags.None),
            ],
        };
        var definitions = new DefinitionSet(
            snapshot.Definitions.Classes,
            snapshot.Definitions.Items,
            snapshot.Definitions.Npcs,
            snapshot.Definitions.Shops,
            new DefinitionCatalog<CryBits.Content.Definitions.TilesetDefinition>([overlapping]));
        var broken = new ContentSnapshot(
            snapshot.Revision,
            snapshot.SchemaVersion,
            definitions,
            snapshot.Maps,
            snapshot.Assets,
            snapshot.Rules,
            snapshot.Localization);

        var gateway = new FakeContentServiceGateway { BaseSnapshot = broken };
        var store = new EditorAssetPayloadStore();
        using var session = new EditorWorkspaceSession(broken, gateway, "test-editor", store);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);
        module.SelectedTileset = module.Tilesets.Single(
            entry => entry.Id == EditorTestData.TilesetId.Value);

        module.ApplyGrid();

        Assert.False(session.HasChanges);
        Assert.Contains("not staged", module.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ApplyGrid_RefusesDuplicateTileIndices()
    {
        ContentSnapshot snapshot = EditorTestData.DefinitionBase();
        var tileset = snapshot.Definitions.Tilesets.Get(EditorTestData.TilesetId);
        var duplicate = tileset with
        {
            Tiles =
            [
                new CryBits.Content.Definitions.TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
                new CryBits.Content.Definitions.TilesetTile(0, 32, 0, 32, 32, false, TileFlags.None),
            ],
        };
        var definitions = new DefinitionSet(
            snapshot.Definitions.Classes,
            snapshot.Definitions.Items,
            snapshot.Definitions.Npcs,
            snapshot.Definitions.Shops,
            new DefinitionCatalog<CryBits.Content.Definitions.TilesetDefinition>([duplicate]));
        var broken = new ContentSnapshot(
            snapshot.Revision,
            snapshot.SchemaVersion,
            definitions,
            snapshot.Maps,
            snapshot.Assets,
            snapshot.Rules,
            snapshot.Localization);

        var gateway = new FakeContentServiceGateway { BaseSnapshot = broken };
        var store = new EditorAssetPayloadStore();
        using var session = new EditorWorkspaceSession(broken, gateway, "test-editor", store);
        using var module = new TilesetEditorViewModel(store);
        module.AttachSession(session);
        module.SelectedTileset = module.Tilesets.Single(
            entry => entry.Id == EditorTestData.TilesetId.Value);

        module.ApplyGrid();

        Assert.False(session.HasChanges);
        Assert.Contains("not staged", module.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            module.EditorDiagnostics,
            diagnostic => diagnostic.Code == TilesetAtlasValidator.DuplicateTileIndex);
    }

    private static EditorWorkspaceSession CreateSession(
        out EditorAssetPayloadStore store,
        out FakeContentServiceGateway gateway)
    {
        ContentSnapshot snapshot = EditorTestData.DefinitionBase();
        store = new EditorAssetPayloadStore();
        gateway = new FakeContentServiceGateway { BaseSnapshot = snapshot };
        return new EditorWorkspaceSession(snapshot, gateway, "test-editor", store);
    }
}
