using CryBits.Editor.Panels.Agent;
using CryBits.Editor.Panels.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>A rule the game cannot take is refused in words a game maker understands.</summary>
public sealed class RulesInputTests
{
    [Fact]
    public Task A_wrong_number_or_colour_is_explained_beside_the_field() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                var ct = TestContext.Current.CancellationToken;
                var dialogs = new EditorAgentDialogs();
                using var provider = EditorComposition.Build(EditorTestData.Options(), dialogs);
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();
                var agent = new EditorAgent(window, editor, dialogs);
                await agent.OpenAsync(folder, ct);
                var shell = editor.Workspace!;
                await agent.ChooseAsync("Modules", "Rules", ct);
                await agent.ClickAsync("Chat", ct);

                await agent.TypeAsync("-1", "Say: minimum level to write", commit: true, ct);
                Assert.Equal(
                    "Say: minimum level to write: Not saved. Enter a whole number, 0 or more.",
                    shell.StatusMessage
                );

                var shown = await agent.TypeAsync("zz", "Global: color", commit: true, ct);
                Assert.False(shown.State.Dirty);
                Assert.Equal("Global: color: Not saved. Use a colour like #FFC85A.", shell.StatusMessage);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });
}
