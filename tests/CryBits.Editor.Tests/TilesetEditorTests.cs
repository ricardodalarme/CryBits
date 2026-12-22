using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editors.Modules.Tilesets;
using CryBits.Editors.Rendering;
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
    public void GenerateGrid_ThenApplyGrid_StagesATypedTilesetUpdate()
    {
        using var session = CreateSession(out _);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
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
        var gateway = new FakeContentStore { BaseSnapshot = withSound };
        using var session = new EditorWorkspaceSession(withSound, gateway);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
        module.AttachSession(session);

        module.SelectAsset(soundId);

        Assert.Equal(ImageSize.Empty, module.PageSize);
        Assert.False(module.GenerateGridCommand.CanExecute(null));
        Assert.Equal("Select an image or a tileset to preview it.", module.PreviewStatus);
    }

    [Fact]
    public void Select_RevealsTheTilesetDocument()
    {
        using var session = CreateSession(out _);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
        module.AttachSession(session);

        bool selected = module.Select(
            DocumentPath.Definition(EditorTestData.TilesetId));

        Assert.True(selected);
        Assert.Equal(EditorTestData.TilesetId.Value, module.SelectedTileset!.Id);
    }

    [Fact]
    public void Usage_ShowsTheReferencingDocumentsAndBlocksRemoval()
    {
        using var session = CreateSession(out _);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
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

        var gateway = new FakeContentStore { BaseSnapshot = broken };
        using var session = new EditorWorkspaceSession(broken, gateway);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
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

        var gateway = new FakeContentStore { BaseSnapshot = broken };
        using var session = new EditorWorkspaceSession(broken, gateway);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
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
        out FakeContentStore gateway)
    {
        ContentSnapshot snapshot = EditorTestData.DefinitionBase();
        gateway = new FakeContentStore { BaseSnapshot = snapshot };
        return new EditorWorkspaceSession(snapshot, gateway);
    }
}
