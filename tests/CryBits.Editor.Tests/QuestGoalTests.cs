using CryBits.Content.Pipeline.Session;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Services;

namespace CryBits.Editor.Tests;

/// <summary>The kinds of quest goal must survive the editor and the project folder.</summary>
public sealed class QuestGoalTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public async Task A_variable_goal_is_added_saved_and_reopened()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<QuestDefinition>();
        var quest = folder.Snapshot.Definitions.Get<QuestDefinition>().Items[0];
        module.SelectedDefinition = module.Definitions.First(entry => entry.Id == quest.Id.Value);

        var form = module.Form<QuestDefinition>();
        var goals = Assert.IsType<PropertyGridListValue>(form.GetValue("Objectives"));
        Assert.False(session.HasChanges);
        var columns = form.Field("Objectives").ListColumns!.Select(static column => column.Name).ToList();
        var added = goals.Rows[0].Values.ToArray();
        added[columns.IndexOf("Kill")] = ReferenceChoice.None;
        added[columns.IndexOf("Item")] = ReferenceChoice.None;
        added[columns.IndexOf("Talk")] = ReferenceChoice.None;
        added[columns.IndexOf("Reach")] = ReferenceChoice.None;
        added[columns.IndexOf("Variable")] = "bridge.planks";
        added[columns.IndexOf("Label")] = "Lay the planks";
        form.SetValue("Objectives", new PropertyGridListValue([.. goals.Rows, new PropertyGridListRow(added)]));

        // Removing an earlier goal must not move the words onto another goal's text key.
        var key = Assert.IsType<QuestDefinition>(form.Record).Objectives[^1].Label;
        var after = Assert.IsType<PropertyGridListValue>(form.GetValue("Objectives"));
        form.SetValue("Objectives", new PropertyGridListValue([.. after.Rows.Skip(1)]));
        Assert.Equal(key, Assert.IsType<QuestDefinition>(form.Record).Objectives[^1].Label);

        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SaveOutcome.Saved, saved.Outcome);

        var reopened = EditorProjects.Open(_game);
        var goal = reopened.Snapshot.Definitions.Get<QuestDefinition>().Items
            .Single(one => one.Id == quest.Id).Objectives[^1];
        Assert.Equal("bridge.planks", goal.Variable);
        Assert.Null(goal.Kill);
        Assert.Null(goal.Reach);
        Assert.True(reopened.Snapshot.Localization.TryGet(goal.Label, out var words));
        Assert.Equal("Lay the planks", words);
    }
}
