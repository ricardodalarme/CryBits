using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Tilesets;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Tests;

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
        module.SelectedTileset = module.Tilesets.Single(entry => entry.Id == EditorTestData.TilesetId.Value);

        Assert.Equal(new ImageSize(256, 256), module.PageSize);
        module.TileWidth = 32;
        module.TileHeight = 32;
        module.GenerateGrid();

        Assert.Equal(64, module.AtlasTiles.Count);
        Assert.Equal(0, module.AtlasTiles[0].Index);
        Assert.Empty(module.EditorDiagnostics);

        module.ApplyGrid();

        var change = Assert.Single(session.Diff().Changes);
        Assert.Equal(ChangeKind.Modified, change.Kind);
        Assert.Equal(EditorTestData.TilesetId.Value, change.Path.Id);
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        var tileset = draft!.Definitions.Tilesets.Get(EditorTestData.TilesetId);
        Assert.Equal(64, tileset.Tiles.Length);
        Assert.Equal(32, tileset.TileWidth);
        Assert.Empty(module.EditorDiagnostics);
    }

    [Fact]
    public void SelectingANonVisualAsset_ClearsThePageAndDisablesGridGeneration()
    {
        var snapshot = EditorTestData.DefinitionBase();
        var soundId = new AssetId(Guid.Parse("99999999-0000-0000-0000-0000000000aa"));
        var assets = new AssetCatalog([
            .. snapshot.Assets.Items,
            new AssetDescriptor(soundId, AssetKind.Sound, ContentHash.FromUtf8("sound"), 0, 0, 0, 0, 0),
        ]);
        var withSound = new ContentSnapshot(
            snapshot.Revision,
            snapshot.SchemaVersion,
            snapshot.Definitions,
            snapshot.Maps,
            assets,
            snapshot.Rules,
            snapshot.Localization
        );
        var gateway = new FakeContentStore { BaseSnapshot = withSound };
        using var session = new ProjectSession(withSound, gateway);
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

        var selected = module.Select(DocumentPath.Definition(EditorTestData.TilesetId));

        Assert.True(selected);
        Assert.Equal(EditorTestData.TilesetId.Value, module.SelectedTileset!.Id);
    }

    [Fact]
    public void Usage_ShowsTheReferencingDocuments()
    {
        using var session = CreateSession(out _);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
        module.AttachSession(session);

        module.SelectAsset(EditorTestData.TextureId);
        Assert.NotNull(module.SelectedAsset);
        Assert.NotEmpty(module.Usages);
        Assert.Contains("map", module.UsageKinds);
        Assert.Contains("tileset", module.UsageKinds);
    }

    [Fact]
    public void ApplyGrid_RefusesOverlappingTiles()
    {
        var snapshot = EditorTestData.DefinitionBase();
        var tileset = snapshot.Definitions.Tilesets.Get(EditorTestData.TilesetId);
        var overlapping = tileset with
        {
            Tiles =
            [
                new Content.Definitions.Tilesets.TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
                new Content.Definitions.Tilesets.TilesetTile(1, 16, 16, 32, 32, false, TileFlags.None),
            ],
        };
        var definitions = new DefinitionSet(
            snapshot.Definitions.Classes,
            snapshot.Definitions.Items,
            snapshot.Definitions.Npcs,
            snapshot.Definitions.Shops,
            new DefinitionCatalog<Content.Definitions.Tilesets.TilesetDefinition>([overlapping])
        );
        var broken = new ContentSnapshot(
            snapshot.Revision,
            snapshot.SchemaVersion,
            definitions,
            snapshot.Maps,
            snapshot.Assets,
            snapshot.Rules,
            snapshot.Localization
        );

        var gateway = new FakeContentStore { BaseSnapshot = broken };
        using var session = new ProjectSession(broken, gateway);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
        module.AttachSession(session);
        module.SelectedTileset = module.Tilesets.Single(entry => entry.Id == EditorTestData.TilesetId.Value);

        module.ApplyGrid();

        Assert.False(session.HasChanges);
        Assert.Contains("not staged", module.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ApplyGrid_RefusesDuplicateTileIndices()
    {
        var snapshot = EditorTestData.DefinitionBase();
        var tileset = snapshot.Definitions.Tilesets.Get(EditorTestData.TilesetId);
        var duplicate = tileset with
        {
            Tiles =
            [
                new Content.Definitions.Tilesets.TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
                new Content.Definitions.Tilesets.TilesetTile(0, 32, 0, 32, 32, false, TileFlags.None),
            ],
        };
        var definitions = new DefinitionSet(
            snapshot.Definitions.Classes,
            snapshot.Definitions.Items,
            snapshot.Definitions.Npcs,
            snapshot.Definitions.Shops,
            new DefinitionCatalog<Content.Definitions.Tilesets.TilesetDefinition>([duplicate])
        );
        var broken = new ContentSnapshot(
            snapshot.Revision,
            snapshot.SchemaVersion,
            definitions,
            snapshot.Maps,
            snapshot.Assets,
            snapshot.Rules,
            snapshot.Localization
        );

        var gateway = new FakeContentStore { BaseSnapshot = broken };
        using var session = new ProjectSession(broken, gateway);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
        module.AttachSession(session);
        module.SelectedTileset = module.Tilesets.Single(entry => entry.Id == EditorTestData.TilesetId.Value);

        module.ApplyGrid();

        Assert.False(session.HasChanges);
        Assert.Contains("not staged", module.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == TilesetAtlasValidator.DuplicateTileIndex
        );
    }

    private static ProjectSession CreateSession(out FakeContentStore gateway)
    {
        var snapshot = EditorTestData.DefinitionBase();
        gateway = new FakeContentStore { BaseSnapshot = snapshot };
        return new ProjectSession(snapshot, gateway);
    }
}
