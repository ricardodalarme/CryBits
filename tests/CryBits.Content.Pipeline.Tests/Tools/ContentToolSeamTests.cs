using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Tools;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using System.Text.Json.Nodes;
using Xunit;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Exercises the content tool seam directly on temporary projects and paths.</summary>
public sealed class ContentToolSeamTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("crybits-tool-seam-").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Find_uses_finds_item_references()
    {
        var project = ContentProject.Create(Path.Combine(_root, "game"), ContentProjectTemplate.Starter);
        project.SetLocalization("en", "shop.test.name", "Test shop");
        var shop = project.AddDefinition(
            DefinitionKind.Shop,
            new JsonObject
            {
                ["id"] = "44444444-4444-4444-8444-444444444444",
                ["name"] = "shop.test.name",
                ["items"] = new JsonArray(new JsonObject
                {
                    ["item"] = "7c1a2d9e-3b84-4c55-8f16-9a0d4e2b6c02",
                    ["buyPrice"] = 10,
                    ["sellPrice"] = 5,
                }),
            });
        Assert.True(shop.Result.IsValid);
        var uses = project.FindUses("item", "7c1a2d9e-3b84-4c55-8f16-9a0d4e2b6c02");
        Assert.Contains(uses, static usage => usage.Source == "shop/44444444-4444-4444-8444-444444444444.items[0].item");
    }

    [Fact]
    public void Empty_project_is_created_and_validated()
    {
        var project = ContentProject.Create(Path.Combine(_root, "empty"), ContentProjectTemplate.Empty);
        Assert.False(project.Validate(TestContext.Current.CancellationToken).HasErrors);
        Assert.Empty(project.ListDefinitions());
        Assert.Empty(project.ListMaps());
    }

    [Fact]
    public void Check_reports_an_unknown_gum_binding_name()
    {
        string root = Path.Combine(_root, "bad-ui");
        var project = ContentProject.Create(root, ContentProjectTemplate.Empty);
        Directory.CreateDirectory(Path.Combine(root, "ui", "Screens"));
        File.WriteAllText(Path.Combine(root, "ui", "Game.gumj"), "{\"Name\":\"Game\"}");
        File.WriteAllText(
            Path.Combine(root, "ui", "Screens", "Main.gusj"),
            "{\"Name\":\"Main\",\"States\":[{\"Name\":\"Default\",\"Variables\":[{\"Name\":\"Label.ValueName\",\"Type\":\"string\",\"ValueAsString\":\"bogus.value\"}]}]}");

        var validation = project.Validate(TestContext.Current.CancellationToken);

        Assert.True(validation.HasErrors);
        Assert.Contains(
            validation.Diagnostics,
            static diagnostic => diagnostic.Code == "content.compile.ui.unknown-binding"
                && diagnostic.Message.Contains("bogus.value", StringComparison.Ordinal)
                && diagnostic.Message.Contains("Main.gusj", StringComparison.Ordinal));
    }

    [Fact]
    public void Schema_describer_reflects_only_supplied_definition_assemblies()
    {
        var text = ContentSchema.Describe("TestWidget", [typeof(TestWidgetDefinition).Assembly]);
        Assert.Contains("size", text, StringComparison.Ordinal);
        Assert.Contains("integer", text, StringComparison.Ordinal);
        var missing = Assert.Throws<ContentToolException>(() => ContentSchema.Describe("TestWidget"));
        Assert.Equal("content.type.unknown", missing.Code);
    }

    [Fact]
    public void Derived_ids_are_stable_and_non_empty()
    {
        var first = ContentToolIds.Derive("item:copper coin");
        var second = ContentToolIds.Derive("item:copper coin");
        Assert.Equal(first, second);
        Assert.NotEqual(Guid.Empty, first);
        Assert.NotEqual(first, ContentToolIds.Derive("item:silver coin"));
    }

    [Fact]
    public void Paths_must_stay_inside_the_project_even_through_symlinks()
    {
        var project = Path.Combine(_root, "project");
        var outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(project);
        Directory.CreateDirectory(outside);
        var secret = Path.Combine(outside, "secret.json");
        File.WriteAllText(secret, "{}");
        var link = Path.Combine(project, "link.json");
        File.CreateSymbolicLink(link, secret);

        Assert.Throws<ContentToolException>(() => ContentPaths.ResolveInsideProject(project, "../outside/secret.json"));
        Assert.Throws<ContentToolException>(() => ContentPaths.ResolveInsideProject(project, secret));
        Assert.Throws<ContentToolException>(() => ContentPaths.ResolveInsideProject(project, "link.json"));
        Assert.Equal(
            Path.Combine(Path.GetFullPath(project), "maps", "ok.json"),
            ContentPaths.ResolveInsideProject(project, "maps/ok.json"));
    }

    /// <summary>A test-only definition uncovered by ContentSchema reflection.</summary>
    public sealed record TestWidgetDefinition : Definition<TestWidgetDefinition>
    {
        /// <summary>The widget size.</summary>
        public required int Size { get; init; }
    }

    [Fact]
    public void Undo_that_would_leave_an_invalid_draft_is_refused()
    {
        var game = Path.Combine(_root, "undo");
        var project = ContentProject.Create(game, ContentProjectTemplate.Starter);
        var itemId = Guid.Parse("7c1a2d9e-3b84-4c55-8f16-9a0d4e2b6c02");
        var invalid = project.ChangeDefinition(DefinitionKind.Item, itemId, new JsonObject { ["price"] = -5 });
        Assert.False(invalid.IsValid);
        var valid = project.ChangeDefinition(DefinitionKind.Item, itemId, new JsonObject { ["price"] = 40 });
        Assert.True(valid.Saved);

        var refused = Assert.Throws<ContentToolException>(() => project.Undo());
        Assert.Equal("content.undo.invalid-draft", refused.Code);
        var saved = ProjectFolder.Open(game).Snapshot.Definitions.Items.Get(new ContentId<ItemDefinition>(itemId));
        Assert.Equal(40, saved.Price);

        var both = project.Undo(2);
        Assert.True(both.Saved);
        var restored = ProjectFolder.Open(game).Snapshot.Definitions.Items.Get(new ContentId<ItemDefinition>(itemId));
        Assert.Equal(25, restored.Price);
    }

    [Fact]
    public void Imported_asset_identities_are_derived_from_path_and_content()
    {
        var source = Path.Combine(_root, "blank.png");
        File.WriteAllBytes(source, BlankTileAsset.Png());
        var first = ProjectFolder.Create(Path.Combine(_root, "first"));
        var second = ProjectFolder.Create(Path.Combine(_root, "second"));
        var beforeFirst = first.Snapshot.Assets.Items.Select(static asset => asset.Id).ToHashSet();
        var beforeSecond = second.Snapshot.Assets.Items.Select(static asset => asset.Id).ToHashSet();

        var afterFirst = first.Import(source, AssetUse.Icon);
        var afterSecond = second.Import(source, AssetUse.Icon);
        var firstId = Assert.Single(afterFirst.Items.Select(static asset => asset.Id), id => !beforeFirst.Contains(id));
        var secondId = Assert.Single(afterSecond.Items.Select(static asset => asset.Id), id => !beforeSecond.Contains(id));
        Assert.Equal(firstId, secondId);

        var beforeAgain = afterFirst.Items.Select(static asset => asset.Id).ToHashSet();
        var afterAgain = first.Import(source, AssetUse.Icon);
        var againId = Assert.Single(afterAgain.Items.Select(static asset => asset.Id), id => !beforeAgain.Contains(id));
        Assert.NotEqual(firstId, againId);
    }
}
