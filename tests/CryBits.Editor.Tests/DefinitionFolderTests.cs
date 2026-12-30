using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Ids;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>The engine's definitions live in one folder per kind.</summary>
public sealed class DefinitionFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "crybits-folders-" + Guid.NewGuid().ToString("N"));

    private string Game => Path.Combine(_root, "game");

    private string Items => Path.Combine(Game, "definitions", "items");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Editing_adding_and_deleting_survive_saving_and_reopening()
    {
        var potionFile = Path.Combine(Items, "health-potion.json");
        ProjectFolder.Create(Game);
        var folder = EditorProjects.Open(Game);
        var potion = Assert.Single(folder.Snapshot.Definitions.Items.Items);
        var tonic = potion with { Id = new ContentId<ItemDefinition>(Guid.NewGuid()), Price = 7 };

        Save(folder, potion with { Price = 40 }, tonic);

        var tonicFile = Path.Combine(Items, $"{tonic.Id.Value:N}.json");
        Assert.True(File.Exists(potionFile));
        Assert.True(File.Exists(tonicFile));
        folder = EditorProjects.Open(Game);
        var items = folder.Snapshot.Definitions.Items;
        Assert.Equal(40, items.Get(potion.Id).Price);
        Assert.Equal(7, items.Get(tonic.Id).Price);

        Save(folder, tonic);

        Assert.False(File.Exists(potionFile));
        Assert.Equal(tonic.Id, Assert.Single(EditorProjects.Open(Game).Snapshot.Definitions.Items.Items).Id);
    }

    [Theory]
    [InlineData(
        "definitions/stray.json", /*lang=json,strict*/
        "{ \"items\": [] }"
    )]
    [InlineData(
        "definitions/items/stray.json", /*lang=json,strict*/
        "{ \"shops\": [] }"
    )]
    public void A_file_outside_the_folder_of_its_kind_stops_the_project_from_opening(string file, string json)
    {
        ProjectFolder.Create(Game);
        File.WriteAllText(Path.Combine(Game, file), json);

        var exception = Assert.Throws<ProjectFolderException>(() => EditorProjects.Open(Game));

        Assert.Contains(file, exception.Message, StringComparison.Ordinal);
    }

    private static void Save(ProjectFolder folder, params ImmutableArray<ItemDefinition> items) =>
        folder.Save(
            folder.Snapshot.WithDefinitions(
                folder.Snapshot.Definitions.With(new DefinitionCatalog<ItemDefinition>(items))
            )
        );
}
