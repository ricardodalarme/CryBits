using CryBits.Content.Maps;
using CryBits.Editor.Panels.Agent;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The layer calls of the editor agent.</summary>
public sealed class MapLayerAgentTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => TestFolders.Delete(_game);

    [Fact]
    public Task An_assistant_adds_changes_and_removes_layers() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var dialogs = new EditorAgentDialogs();
            using var provider = EditorComposition.Build(EditorTestData.Options(), dialogs);
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            AvaloniaTestHost.Pump();
            var agent = new EditorAgent(window, editor, dialogs);
            await agent.OpenAsync(_game, ct);
            var shell = editor.Workspace!;
            var maps = (MapEditorViewModel)shell.Modules.Single(static module => module.Id == "maps");
            IEnumerable<string> Names() => maps.Draft.Map!.Definition.DrawOrder().Select(static layer => layer.Name);

            await agent.AddLayerAsync("Roof", MapLayerKind.Fringe, ct);
            Assert.Equal(["Ground", "Fringe", "Roof"], Names());

            // Already fringe: the kind is skipped and the move still happens.
            await agent.ChangeLayerAsync("Roof", "", MapLayerKind.Fringe, moveUp: false, ct);
            Assert.Equal(["Ground", "Roof", "Fringe"], Names());

            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                agent.ChangeLayerAsync("Fringe", "Top", kind: null, moveUp: true, ct)
            );
            Assert.Contains("already is the top layer", refused.Message, StringComparison.Ordinal);
            Assert.Equal(["Ground", "Roof", "Fringe"], Names());

            await agent.ChangeLayerAsync("Roof", "Shade", MapLayerKind.Ground, moveUp: false, ct);
            Assert.Equal(["Shade", "Ground", "Fringe"], Names());
            shell.Undo();
            Assert.Equal(["Ground", "Roof", "Fringe"], Names());

            await agent.RemoveLayerAsync("Roof", ct);
            Assert.Equal(["Ground", "Fringe"], Names());

            var last = await Assert.ThrowsAsync<InvalidOperationException>(() => agent.RemoveLayerAsync("Fringe", ct));
            Assert.Contains("at least one fringe layer", last.Message, StringComparison.Ordinal);
        });
}
