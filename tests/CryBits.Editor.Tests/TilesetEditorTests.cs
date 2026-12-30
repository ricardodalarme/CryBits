using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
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

        Assert.Equal(new ImageSize(256, 256), module.Atlas.PageSize);
        module.Grid.TileWidth = 32;
        module.Grid.TileHeight = 32;
        module.Grid.GenerateGrid();

        Assert.Equal("8 × 8", module.Grid.PageTiles);
        Assert.Equal(64, module.Atlas.Tiles.Count);
        Assert.Equal(0, module.Atlas.Tiles[0].Index);
        Assert.Empty(module.EditorDiagnostics);

        module.Grid.ApplyGrid();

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
    public void LookingAtAnotherAsset_KeepsTheGridOnTheTilesetImage()
    {
        using var session = CreateSession(out _);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
        module.AttachSession(session);

        module.Usage.SelectAsset(EditorTestData.IconId);

        Assert.Equal(new ImageSize(256, 256), module.Atlas.PageSize);
    }

    [Fact]
    public void ChoosingAnotherTileset_ShowsTheUsageOfItsImage()
    {
        using var session = CreateSession(out _);
        using var module = new TilesetEditorViewModel(EditorAssetImageSource.Empty);
        module.AttachSession(session);
        module.Creator.NewName = "Second";
        module.Creator.NewImage = module.Creator.Images.First(image => image.Id == EditorTestData.TextureId);
        var first = module.SelectedTileset!;
        Assert.True(module.Creator.CreateTileset(), module.Status);
        module.Usage.SelectAsset(EditorTestData.IconId);

        module.SelectedTileset = module.Tilesets.Single(entry => entry.Id == first.Id);

        Assert.Equal(EditorTestData.TextureId, module.Usage.SelectedAsset!.Id);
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

        module.Usage.SelectAsset(EditorTestData.TextureId);
        Assert.NotNull(module.Usage.SelectedAsset);
        Assert.Contains(module.Usage.Used.Rows, static row => row.Kind == "map");
        Assert.Contains(module.Usage.Used.Rows, static row => row.Kind == "tileset");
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
                new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
                new TilesetTile(1, 16, 16, 32, 32, false, TileFlags.None),
            ],
        };
        var definitions = new DefinitionSet(
            snapshot.Definitions.Classes,
            snapshot.Definitions.Items,
            snapshot.Definitions.Npcs,
            snapshot.Definitions.Shops,
            new DefinitionCatalog<TilesetDefinition>([overlapping])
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

        module.Grid.ApplyGrid();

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
                new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
                new TilesetTile(0, 32, 0, 32, 32, false, TileFlags.None),
            ],
        };
        var definitions = new DefinitionSet(
            snapshot.Definitions.Classes,
            snapshot.Definitions.Items,
            snapshot.Definitions.Npcs,
            snapshot.Definitions.Shops,
            new DefinitionCatalog<TilesetDefinition>([duplicate])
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

        module.Grid.ApplyGrid();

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
