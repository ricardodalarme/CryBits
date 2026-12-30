using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Tests;

/// <summary>The shell's Play command: it saves first and reports the Play service state.</summary>
public sealed class PlayShellTests
{
    [Fact]
    public Task PlayCommand_saves_the_project_and_starts_playback_on_the_open_map() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var project = StarterGameCopy.Create();
            try
            {
                var play = new FakeEditorPlayService();
                using var shell = new ShellViewModel(new FakeEditorDialogs(), EditorTestData.Options(), play);
                await shell.Projects.OpenProjectAsync(project, TestContext.Current.CancellationToken);
                shell.ApplyEdit(new SetLocalizationEdit("en", new LocalizationKey("editor.play.test"), "ok"));
                var maps = Assert.IsType<MapEditorViewModel>(
                    shell.Modules.Single(static module => module.Id == "maps")
                );
                Assert.NotNull(maps.Draft.Map);
                Assert.True(shell.Checking.IsDirty);
                Assert.True(shell.Playing.PlayCommand.CanExecute(null));

                await shell.Playing.PlayCommand.ExecuteAsync();

                Assert.Single(play.Requests);
                Assert.Equal(project, play.Requests[0].ProjectFolder);
                Assert.Equal(maps.Draft.Map.Definition.Id, play.Requests[0].StartMap);
                Assert.False(shell.Checking.IsDirty);
                Assert.True(shell.Playing.IsPlaying);
                Assert.Equal("Playing", shell.Playing.PlayStatus);
                Assert.Contains("[editor] Playing", shell.Playing.PlayOutput, StringComparison.Ordinal);

                shell.Playing.StopPlayCommand.Execute(null);

                Assert.Equal(1, play.StopCalls);
                Assert.False(shell.Playing.IsPlaying);
                Assert.Equal(shell.Playing.PlayStatus, shell.StatusMessage);
            }
            finally
            {
                try
                {
                    Directory.Delete(project, recursive: true);
                }
                catch (IOException)
                {
                    // A locked temporary folder is left to the system.
                }
            }
        });

    [Fact]
    public void PlayCommand_is_disabled_before_a_project_is_open()
    {
        using var shell = new ShellViewModel(
            new FakeEditorDialogs(),
            EditorTestData.Options(),
            new FakeEditorPlayService()
        );

        Assert.False(shell.Playing.PlayCommand.CanExecute(null));
        Assert.False(shell.Playing.StopPlayCommand.CanExecute(null));
    }
}
