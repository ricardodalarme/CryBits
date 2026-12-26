using CryBits.Content.Pipeline.Session;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Rules;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Services;

namespace CryBits.Editor.Tests;

/// <summary>A loot table authored in the editor must come back from the project folder.</summary>
public sealed class LootTableProjectFolderTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public async Task A_loot_table_is_created_changed_and_removed_across_reopening()
    {
        var id = new ContentId<LootTableDefinition>(Guid.Parse("10070000-0000-4000-8000-0000000000fe"));
        var before = Tables().Count;
        var first = Tables()[0];

        await Save(new AddDefinitionEdit<LootTableDefinition>(first with { Id = id, Rolls = 2, NoRepeats = true }));
        var created = Assert.Single(Tables(), table => table.Id == id);
        Assert.Equal(2, created.Rolls);
        Assert.True(created.NoRepeats);
        Assert.Equal(first.Entries.Length, created.Entries.Length);

        await Save(new UpdateDefinitionEdit<LootTableDefinition>(id, created with { Rolls = 3 }));
        Assert.Equal(3, Tables().Single(table => table.Id == id).Rolls);

        await Save(new RemoveDefinitionEdit<LootTableDefinition>(id));
        Assert.Equal(before, Tables().Count);
    }

    [Fact]
    public void The_test_roll_shows_what_the_sample_slime_really_drops()
    {
        var snapshot = EditorProjects.Open(_game).Snapshot;
        var slime = snapshot.Definitions.Npcs.Items.Single(static npc => npc.Name.Value == "npc.slime.name");

        var tallies = LootTest.Run(10_000, 1, (ref DeterministicRandom random, ICollection<LootResult> results) =>
            LootRoller.Roll(slime, snapshot.Definitions.LootTables, ref random, 1000, null, results));

        var gold = tallies.Single(tally => snapshot.Definitions.Items.Items.Single(item => item.Id == tally.Item).Name.Value == "item.gold.name");
        Assert.Equal(10_000, gold.Uses);
    }

    private IReadOnlyList<LootTableDefinition> Tables() =>
        [.. EditorProjects.Open(_game).Snapshot.Definitions.LootTables.Items];

    private async Task Save(WorkspaceEdit edit)
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        session.Apply(edit);
        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SaveOutcome.Saved, saved.Outcome);
    }
}
