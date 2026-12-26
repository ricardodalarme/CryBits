using CryBits.Content.Pipeline.Session;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Services;

namespace CryBits.Editor.Tests;

/// <summary>A spell authored in the editor must come back as a spell, from the file it lives in.</summary>
public sealed class SpellProjectFolderTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public async Task A_spell_is_created_changed_and_removed_across_reopening()
    {
        var id = new ContentId<SpellDefinition>(Guid.Parse("e2201000-0000-4000-8000-0000000000fe"));
        var statuses = EditorProjects.Open(_game).Snapshot.Definitions.Statuses.Items.Count;

        await Save(spells => new AddDefinitionEdit<SpellDefinition>(spells[0] with { Id = id, Key = "ice_shard" }));
        var created = Assert.Single(Spells(), spell => spell.Id == id);

        var existing = Spells().Single(static spell => spell.Key == "firebolt");
        await Save(_ => new UpdateDefinitionEdit<SpellDefinition>(existing.Id, existing with { ManaCost = 9 }));
        await Save(_ => new UpdateDefinitionEdit<SpellDefinition>(id, created with { ManaCost = 3 }));
        Assert.Equal(9, Spells().Single(spell => spell.Id == existing.Id).ManaCost);
        Assert.Equal(3, Spells().Single(spell => spell.Id == id).ManaCost);

        var dash = Spells().Single(static spell => spell.Key == "dash");
        await Save(_ => new RemoveDefinitionEdit<SpellDefinition>(id));
        await Save(_ => new RemoveDefinitionEdit<SpellDefinition>(dash.Id));
        Assert.DoesNotContain(Spells(), spell => spell.Id == id || spell.Id == dash.Id);
        Assert.Equal(statuses, EditorProjects.Open(_game).Snapshot.Definitions.Statuses.Items.Count);
    }

    [Fact]
    public void A_spell_without_a_projectile_or_a_sound_is_complete()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        var mend = Spells().Single(static spell => spell.Key == "mend") with { CastSound = AssetId.Empty };
        var form = new DefinitionForm(typeof(SpellDefinition), DefinitionFormRegistry.Default, session);

        form.LoadExisting(mend);

        Assert.Empty(form.Issues);
    }

    private IReadOnlyList<SpellDefinition> Spells() =>
        [.. EditorProjects.Open(_game).Snapshot.Definitions.Spells.Items];

    private async Task Save(Func<IReadOnlyList<SpellDefinition>, WorkspaceEdit> edit)
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        session.Apply(edit(Spells()));
        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SaveOutcome.Saved, saved.Outcome);
    }
}
