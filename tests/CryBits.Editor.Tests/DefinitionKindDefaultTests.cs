using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

public sealed class DefinitionKindDefaultTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public Task Definitions_opens_on_the_first_kind_of_the_tree() =>
        AvaloniaTestHost.Run(() =>
        {
            var folder = EditorProjects.Open(_game);
            using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
            using var module = new DefinitionEditorViewModel(session);

            Assert.Equal(module.Tree.Groups[0].Kinds[0].Title, module.SelectedKind.Title);
        });
}
