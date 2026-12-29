using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>The reason a locked answer shows must survive the editor and the project folder.</summary>
public sealed class LockedChoiceTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public async Task The_locked_reason_of_an_answer_is_saved_and_reopened()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<DialogueDefinition>();
        module.SelectedDefinition = module.Definitions.First(entry =>
            module.DialogueForm.Id == entry.Id || Dialogue(folder, entry.Id).Nodes.Any(static n => n.Choices.Length > 0)
        );
        var id = module.DialogueForm.Id;

        module.DialogueForm.Nodes.First(static node => node.Choices.Count > 0).Choices[0].LockedText =
            "needs Strength 15";
        Assert.True(module.DialogueForm.Commit());
        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SaveOutcome.Saved, saved.Outcome);

        var reopened = EditorProjects.Open(_game);
        var choice = Dialogue(reopened, id).Nodes.First(static node => node.Choices.Length > 0).Choices[0];
        Assert.True(reopened.Snapshot.Localization.TryGet(choice.LockedText, out var reason));
        Assert.Equal("needs Strength 15", reason);
    }

    private static DialogueDefinition Dialogue(ProjectFolder folder, Guid id) =>
        folder.Snapshot.Definitions.Get<DialogueDefinition>().Items.Single(dialogue => dialogue.Id.Value == id);
}
