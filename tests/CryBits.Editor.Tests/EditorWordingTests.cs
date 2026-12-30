using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Editor.Tests;

/// <summary>What the game maker leaves half done is said or cleaned up.</summary>
public sealed class EditorWordingTests
{
    [Fact]
    public void Removing_a_definition_removes_the_words_only_it_used()
    {
        var folder = StarterGameCopy.Create();
        try
        {
            using var session = ProjectSession.Open(ProjectFolder.Open(folder));
            Assert.True(session.TryGetDraftSnapshot(out var before));
            var item = before.Definitions.Items.Items[0];

            session.ApplyAll(ContentReferences.Removal(before, ContentType.Of(item.GetType()), item.Id.Value));

            Assert.True(session.TryGetDraftSnapshot(out var after));
            Assert.All(after.Localization.Locales.Values, locale =>
                Assert.False(locale.Entries.ContainsKey(item.Name))
            );
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_dialogue_line_without_a_key_blocks_and_one_without_text_warns()
    {
        var folder = StarterGameCopy.Create();
        try
        {
            using var session = ProjectSession.Open(ProjectFolder.Open(folder));
            Assert.True(session.TryGetDraftSnapshot(out var content));
            var dialogue = content.Definitions.Get<DialogueDefinition>().All[0];

            session.Apply(
                new UpdateDefinitionEdit<DialogueDefinition>(
                    dialogue.Id,
                    dialogue with
                    {
                        Nodes = dialogue.Nodes.Add(new DialogueNode { Key = "", Text = default }),
                    }
                )
            );

            var diagnostics = session.Validate(TestContext.Current.CancellationToken).Diagnostics;
            Assert.Contains(diagnostics, d => d.Message.StartsWith("A line has no key.", StringComparison.Ordinal));
            Assert.Contains(diagnostics, d => d.Message.EndsWith("has no text.", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
