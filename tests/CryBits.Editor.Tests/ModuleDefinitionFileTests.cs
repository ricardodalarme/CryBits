using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Validation;
using CryBits.Core.Ids;
using CryBits.Editor.Workspace;
using Mining.Shared;

namespace CryBits.Editor.Tests;

/// <summary>Module definition files a person wrote survive a save, and their ids are checked.</summary>
public sealed class ModuleDefinitionFileTests : IDisposable
{
    private static readonly ContentId<OreDefinition> CopperId = new(Guid.Parse("0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b"));

    private readonly string _game = StarterGameCopy.CreateWithMiningModule();

    private string Ores => Path.Combine(_game, "definitions", "mygame.ore");

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public void Editing_a_hand_written_module_file_updates_that_file()
    {
        var file = HandWriteCopper();
        var folder = EditorProjects.Open(_game);
        var files = Directory.GetFiles(Ores).Length;

        folder.Save(
            WithOres(folder.Snapshot, ores =>
                ores.Select(ore => ore.Id == CopperId ? ore with { Experience = 40 } : ore)
            )
        );
        folder.Save(
            WithOres(folder.Snapshot, ores =>
                ores.Select(ore => ore.Id == CopperId ? ore with { Experience = 41 } : ore)
            )
        );

        Assert.Equal(files, Directory.GetFiles(Ores).Length);
        var text = File.ReadAllText(file);
        Assert.Contains("\"Experience\": 41,", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"experience\"", text, StringComparison.Ordinal);
        Assert.Equal(41, EditorProjects.Open(_game).Snapshot.Definitions.Get<OreDefinition>().Get(CopperId).Experience);
    }

    [Fact]
    public void Removing_a_hand_written_module_definition_deletes_its_file()
    {
        var file = HandWriteCopper();
        var folder = EditorProjects.Open(_game);

        folder.Save(WithOres(folder.Snapshot, ores => ores.Where(ore => ore.Id != CopperId)));

        Assert.False(File.Exists(file));
        Assert.False(EditorProjects.Open(_game).Snapshot.Definitions.Get<OreDefinition>().TryGet(CopperId, out _));
    }

    [Fact]
    public void A_module_file_renamed_outside_is_edited_where_it_is_now()
    {
        var file = HandWriteCopper();
        var folder = EditorProjects.Open(_game);
        var renamed = Path.Combine(Ores, "renamed.json");
        File.Move(file, renamed);
        var files = Directory.GetFiles(Ores).Length;
        var edited = WithOres(folder.Snapshot, ores =>
            ores.Select(ore => ore.Id == CopperId ? ore with { Experience = 40 } : ore)
        );

        Assert.Throws<ProjectFolderChangedException>(() => folder.Save(edited));
        folder.Save(edited, overwriteExternalChanges: true);

        Assert.Equal(files, Directory.GetFiles(Ores).Length);
        Assert.Contains("\"Experience\": 40", File.ReadAllText(renamed), StringComparison.Ordinal);
    }

    [Fact]
    public void A_module_file_deleted_outside_is_written_again_only_when_the_maker_agrees()
    {
        var file = HandWriteCopper();
        var folder = EditorProjects.Open(_game);
        File.Delete(file);
        var edited = WithOres(folder.Snapshot, ores =>
            ores.Select(ore => ore.Id == CopperId ? ore with { Experience = 40 } : ore)
        );

        Assert.Throws<ProjectFolderChangedException>(() => folder.Save(edited));
        folder.Save(edited, overwriteExternalChanges: true);

        Assert.Equal(40, EditorProjects.Open(_game).Snapshot.Definitions.Get<OreDefinition>().Get(CopperId).Experience);
    }

    [Fact]
    public void Removing_a_definition_whose_file_is_already_deleted_saves()
    {
        var file = HandWriteCopper();
        var folder = EditorProjects.Open(_game);
        File.Delete(file);

        folder.Save(WithOres(folder.Snapshot, ores => ores.Where(ore => ore.Id != CopperId)));

        Assert.False(EditorProjects.Open(_game).Snapshot.Definitions.Get<OreDefinition>().TryGet(CopperId, out _));
    }

    [Fact]
    public void An_id_inside_a_module_definition_that_does_not_exist_is_an_error()
    {
        var folder = EditorProjects.Open(_game);
        Assert.DoesNotContain(ContentValidator.Validate(folder.Snapshot, folder.Effects).Diagnostics, static d =>
            d.Code == ValidationCodes.MissingModuleReference
        );
        var gone = new ContentId<ItemDefinition>(Guid.Parse("0198f2d4-6c1a-7b3e-9d20-000000000001"));

        var broken = WithOres(folder.Snapshot, ores =>
            ores.Select(ore => ore.Id == CopperId ? ore with { Drop = gone } : ore)
        );

        var problem = Assert.Single(ContentValidator.Validate(broken, folder.Effects).Diagnostics, static d =>
            d.Code == ValidationCodes.MissingModuleReference
        );
        Assert.Contains("'drop'", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Saving_an_edit_to_something_else_keeps_the_module_definitions()
    {
        var folder = EditorProjects.Open(_game);
        var files = Directory.GetFiles(Ores).Length;
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        var item = folder.Snapshot.Definitions.Items.Items[0];

        session.Apply(new UpdateDefinitionEdit<ItemDefinition>(item.Id, item with { Price = item.Price + 1 }));
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        Assert.NotNull(draft.Definitions.Find(typeof(OreDefinition)));
        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SaveOutcome.Saved, saved.Outcome);
        Assert.Equal(files, Directory.GetFiles(Ores).Length);
    }

    [Fact]
    public void A_value_the_module_refuses_is_an_error_and_the_project_still_opens()
    {
        var file = HandWriteCopper();
        File.WriteAllText(file, File.ReadAllText(file).Replace("25,", "0,", StringComparison.Ordinal));

        var folder = EditorProjects.Open(_game);

        var problem = Assert.Single(ContentValidator.Validate(folder.Snapshot, folder.Effects).Diagnostics, static d =>
            d.Code == ValidationCodes.InvalidModuleDefinition
        );
        Assert.Contains("experience", problem.Message, StringComparison.Ordinal);
        Assert.Equal($"mygame.ore/{CopperId.Value:D}", problem.Source);
    }

    [Fact]
    public void A_module_definition_with_an_empty_name_is_an_error()
    {
        var file = HandWriteCopper();
        File.WriteAllText(file, File.ReadAllText(file).Replace("ore.copper.name", "", StringComparison.Ordinal));

        var folder = EditorProjects.Open(_game);

        var problem = Assert.Single(ContentValidator.Validate(folder.Snapshot, folder.Effects).Diagnostics, static d =>
            d.Code == ValidationCodes.InvalidModuleDefinition
        );
        Assert.Contains("'name' is empty", problem.Message, StringComparison.Ordinal);
    }

    private static ContentSnapshot WithOres(
        ContentSnapshot snapshot,
        Func<IEnumerable<OreDefinition>, IEnumerable<OreDefinition>> change
    ) =>
        snapshot.WithDefinitions(
            snapshot.Definitions.With(
                new DefinitionCatalog<OreDefinition>(change(snapshot.Definitions.Get<OreDefinition>().Items))
            )
        );

    // Another casing and a trailing comma, both of which the loader accepts.
    private string HandWriteCopper()
    {
        var file = Directory
            .GetFiles(Ores, "*.json")
            .Single(path => File.ReadAllText(path).Contains(CopperId.Value.ToString(), StringComparison.Ordinal));
        File.WriteAllText(
            file,
            $$"""
            {
              "Id": "{{CopperId.Value}}",
              "name": "ore.copper.name",
              "Experience": 25,
            }
            """
        );
        return file;
    }
}
