using System.Text.Json.Nodes;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Tests.Compiler;
using CryBits.Content.Pipeline.Tools;
using CryBits.Content.Reading;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Tools;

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
            ContentType.Of<ShopDefinition>(),
            new JsonObject
            {
                ["id"] = "44444444-4444-4444-8444-444444444444",
                ["name"] = "shop.test.name",
                ["items"] = new JsonArray(
                    new JsonObject
                    {
                        ["item"] = "7c1a2d9e-3b84-4c55-8f16-9a0d4e2b6c02",
                        ["buyPrice"] = 10,
                        ["sellPrice"] = 5,
                    }
                ),
            }
        );
        Assert.True(shop.Result.IsValid);
        var uses = project.FindUses("item", "7c1a2d9e-3b84-4c55-8f16-9a0d4e2b6c02");
        Assert.Contains(uses, static usage =>
            usage.Source == "shop/44444444-4444-4444-8444-444444444444.items[0].item"
        );
    }

    [Fact]
    public void Find_uses_finds_new_definition_catalogs_and_stat_keys()
    {
        var project = ContentProject.Create(Path.Combine(_root, "new-uses"), ContentProjectTemplate.Starter);
        project.SetLocalization("en", "stat.luck.name", "Luck");
        project.SetLocalization("en", "stat.max_luck.name", "Maximum luck");
        project.SetLocalization("en", "item.test_luck.name", "Lucky blade");
        var stat = new JsonObject
        {
            ["id"] = "91000000-0000-4000-8000-000000000001",
            ["key"] = "luck",
            ["name"] = "stat.luck.name",
            ["startingValue"] = 1,
        };
        var added = project.AddDefinition(ContentType.Of<StatDefinition>(), stat);
        Assert.True(added.Result.IsValid);
        var derived = project.AddDefinition(
            ContentType.Of<StatDefinition>(),
            new JsonObject
            {
                ["id"] = "91000000-0000-4000-8000-000000000002",
                ["key"] = "max_luck",
                ["name"] = "stat.max_luck.name",
                ["formula"] = "luck * 2",
            }
        );
        Assert.True(derived.Result.IsValid);
        var item = project.AddDefinition(
            ContentType.Of<ItemDefinition>(),
            new JsonObject
            {
                ["id"] = "91000000-0000-4000-8000-000000000003",
                ["name"] = "item.test_luck.name",
                ["icon"] = "0b6f6c1e-5a43-4f0e-9d0b-2f5c1a7e4b01",
                ["kind"] = "equipment",
                ["equipSlot"] = "weapon",
                ["stackable"] = false,
                ["maxStack"] = 1,
                ["price"] = 10,
                ["potionExperience"] = 0,
                ["modifiers"] = new JsonArray(),
                ["effects"] = new JsonArray(),
                ["statModifiers"] = new JsonArray(new JsonObject { ["statKey"] = "luck", ["amount"] = 2 }),
            }
        );
        Assert.True(
            item.Result.IsValid,
            string.Join("; ", item.Result.Validation.Diagnostics.Select(static d => d.Message))
        );

        var uses = project.FindUses("stat", "luck");
        Assert.Contains(uses, static usage => usage.Source == "stat/91000000-0000-4000-8000-000000000002.formula");
        Assert.Contains(uses, static usage =>
            usage.Source == "item/91000000-0000-4000-8000-000000000003.statModifiers[0]"
        );
        Assert.Contains(uses, static usage => usage.Kind == "item");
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
        var root = Path.Combine(_root, "bad-ui");
        var project = ContentProject.Create(root, ContentProjectTemplate.Empty);
        Directory.CreateDirectory(Path.Combine(root, "ui", "Screens"));
        File.WriteAllText(
            Path.Combine(root, "ui", "Game.gumj"), /*lang=json,strict*/
            "{\"Name\":\"Game\"}"
        );
        File.WriteAllText(
            Path.Combine(root, "ui", "Screens", "Main.gusj"),
            /*lang=json,strict*/
            "{\"Name\":\"Main\",\"States\":[{\"Name\":\"Default\",\"Variables\":[{\"Name\":\"Label.ValueName\",\"Type\":\"string\",\"ValueAsString\":\"bogus.value\"}]}]}"
        );

        var validation = project.Validate(TestContext.Current.CancellationToken);

        Assert.True(validation.HasErrors);
        Assert.Contains(validation.Diagnostics, static diagnostic =>
            diagnostic.Code == "content.compile.ui.unknown-binding"
            && diagnostic.Message.Contains("bogus.value", StringComparison.Ordinal)
            && diagnostic.Message.Contains("Main.gusj", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void Describing_a_cutscene_names_every_kind_of_step()
    {
        var text = ContentSchema.Describe("cutscene");

        Assert.All(ContentVocabulary.BuiltIn.Of<CutsceneStep>(), step =>
            Assert.Contains(step.Name + " {", text, StringComparison.Ordinal)
        );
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
            ContentPaths.ResolveInsideProject(project, "maps/ok.json")
        );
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
        var invalid = project.ChangeDefinition(
            ContentType.Of<ItemDefinition>(),
            itemId,
            new JsonObject { ["price"] = -5 }
        );
        Assert.False(invalid.IsValid);
        var valid = project.ChangeDefinition(
            ContentType.Of<ItemDefinition>(),
            itemId,
            new JsonObject { ["price"] = 40 }
        );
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
        File.WriteAllBytes(source, WorkspaceFiles.Texture(16, 16, 10, 20, 30));
        var first = ProjectFolder.Create(Path.Combine(_root, "first"));
        var second = ProjectFolder.Create(Path.Combine(_root, "second"));
        var beforeFirst = first.Snapshot.Assets.Items.Select(static asset => asset.Id).ToHashSet();
        var beforeSecond = second.Snapshot.Assets.Items.Select(static asset => asset.Id).ToHashSet();

        var afterFirst = first.Import(source, AssetUse.Icon);
        var afterSecond = second.Import(source, AssetUse.Icon);
        var firstId = Assert.Single(afterFirst.Items.Select(static asset => asset.Id), id => !beforeFirst.Contains(id));
        var secondId = Assert.Single(afterSecond.Items.Select(static asset => asset.Id), id =>
            !beforeSecond.Contains(id)
        );
        Assert.Equal(firstId, secondId);

        var beforeAgain = afterFirst.Items.Select(static asset => asset.Id).ToHashSet();
        var afterAgain = first.Import(source, AssetUse.Icon);
        var againId = Assert.Single(afterAgain.Items.Select(static asset => asset.Id), id => !beforeAgain.Contains(id));
        Assert.NotEqual(firstId, againId);
    }

    [Fact]
    public void Map_minimap_settings_round_trip_and_omit_default_json()
    {
        var game = Path.Combine(_root, "minimap");
        var project = ContentProject.Create(game, ContentProjectTemplate.Starter);
        if (project.Snapshot.Maps.Items.Count == 0)
        {
            Assert.True(project.CreateMap("Town", 20, 15).Result.Saved);
        }

        var map = project.Snapshot.Maps.Items[0].Definition;
        Assert.True(map.Minimap.Enabled);
        Assert.Null(map.Minimap.Picture);
        Assert.DoesNotContain("\"minimap\"", project.ReadMapJson(map.Id), StringComparison.Ordinal);

        var png = Path.Combine(_root, "minimap-pic.png");
        File.WriteAllBytes(png, WorkspaceFiles.Texture(16, 16, 10, 20, 30));
        var beforeAssets = project.Snapshot.Assets.Items.Select(static a => a.Id).ToHashSet();
        ProjectFolder.Open(game).Import(png, AssetUse.Icon);
        project = ContentProject.Open(game);
        var texture = project
            .Snapshot.Assets.Items.First(a => a.Kind == AssetKind.Texture && !beforeAssets.Contains(a.Id))
            .Id;
        var disabled = project.SetMapMinimap(map.Id, enabled: false, picture: texture);
        Assert.True(disabled.Saved);
        Assert.Contains("\"minimap\"", project.ReadMapJson(map.Id), StringComparison.Ordinal);

        var reopened = ProjectFolder.Open(game).Snapshot.Maps.Items.Single(m => m.Definition.Id == map.Id).Definition;
        Assert.False(reopened.Minimap.Enabled);
        Assert.Equal(texture, reopened.Minimap.Picture);
        Assert.Contains(project.FindUses("asset", texture.Value.ToString("D")), usage =>
            usage.Source.Contains(map.Id.Value.ToString("D"), StringComparison.Ordinal)
        );

        var bundlePath = Path.Combine(_root, "minimap.cbz");
        var compiled = ContentCompiler.Compile(
            new ContentCompileRequest(
                game,
                Path.Combine(game, "assets"),
                project.Snapshot.Revision,
                ContentSchemaVersion.Current,
                Strict: false,
                bundlePath
            )
        );
        Assert.True(compiled.Success, string.Join(", ", compiled.Diagnostics.Select(static d => d.Message)));
        var read = ContentBundleSnapshotReader.Read(
            File.ReadAllBytes(bundlePath),
            ContentSchemaIdentity.Compute(ContentSchemaVersion.Current)
        );
        Assert.True(read.Success, read.Error?.Message);
        var bundleMap = read.Snapshot!.Maps.Items.Single(m => m.Definition.Id == map.Id).Definition;
        Assert.False(bundleMap.Minimap.Enabled);
        Assert.Equal(texture, bundleMap.Minimap.Picture);

        var restored = project.SetMapMinimap(map.Id, enabled: true, picture: null);
        Assert.True(restored.Saved);
        Assert.DoesNotContain("\"minimap\"", project.ReadMapJson(map.Id), StringComparison.Ordinal);
    }
}
