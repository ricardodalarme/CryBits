using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CryBits.Editor.Panels.Agent;
using CryBits.Editor.Panels.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Leaving a project with unsaved work asks first, and does what was answered.</summary>
public sealed class UnsavedCloseTests
{
    private const string Price = "4321";

    public enum Leave
    {
        Window,
        Project,
    }

    [Theory]
    [InlineData(Leave.Window, "Save all", true, true)]
    [InlineData(Leave.Window, "Discard", true, false)]
    [InlineData(Leave.Window, "Cancel", false, false)]
    [InlineData(Leave.Project, "Save all", true, true)]
    [InlineData(Leave.Project, "Discard", true, false)]
    [InlineData(Leave.Project, "Cancel", false, false)]
    public Task Leaving_with_changes_does_what_was_answered(Leave leave, string answer, bool left, bool saved) =>
        RunAsync(commit: true, leave, answer, left, saved);

    [Fact]
    public Task A_value_still_being_typed_is_asked_about_when_the_window_closes() =>
        RunAsync(commit: false, Leave.Window, "Save all", left: true, saved: true);

    private static Task RunAsync(bool commit, Leave leave, string answer, bool left, bool saved) =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                var ct = TestContext.Current.CancellationToken;
                using var provider = EditorComposition.Build(EditorTestData.Options());
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                var closed = false;
                window.Closed += (_, _) => closed = true;
                window.Show();
                AvaloniaTestHost.Pump();
                // The agent only drives the screens; questions go to the dialogs a person sees.
                var agent = new EditorAgent(window, editor, new EditorAgentDialogs());
                await agent.OpenAsync(folder, ct);
                await agent.ChooseAsync("Modules", "Definitions", ct);
                await agent.ClickAsync("Items", ct);
                await agent.ClickAsync("Health potion", ct);
                await agent.TypeAsync(Price, "Price", commit, ct);

                var leaving = Task.CompletedTask;
                if (leave == Leave.Window)
                {
                    window.Close();
                }
                else
                {
                    leaving = editor.CloseProjectAsync(ct);
                }

                AvaloniaTestHost.Pump();
                Assert.False(closed);
                var button = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button =>
                    button.Content as string == answer
                );
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                button.Command?.Execute(button.CommandParameter);
                await leaving.WaitAsync(TimeSpan.FromSeconds(10), ct);
                // Saving runs off the thread that draws, so the window closes a little after the answer.
                for (var i = 0; i < 200 && left && !(leave == Leave.Window ? closed : editor.Workspace is null); i++)
                {
                    await Task.Delay(20, ct);
                    AvaloniaTestHost.Pump();
                }

                AvaloniaTestHost.Pump();
                Assert.Equal(left && leave == Leave.Window, closed);
                Assert.Equal(left && leave == Leave.Project, editor.Workspace is null);
                var written = Directory
                    .EnumerateFiles(Path.Combine(folder, "definitions", "items"))
                    .Any(file => File.ReadAllText(file).Contains(Price, StringComparison.Ordinal));
                Assert.Equal(saved, written);
                if (!left)
                {
                    Assert.True(editor.Workspace!.Checking.IsDirty);
                    window.Hide();
                }
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });
}
