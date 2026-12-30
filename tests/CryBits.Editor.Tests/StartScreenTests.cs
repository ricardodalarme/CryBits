using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using CryBits.Editor.Panels.Agent;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The screen shown while no project is open, and the ways into and out of a project.</summary>
public sealed class StartScreenTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("crybits-start-").FullName;
    private readonly List<string> _games = [];
    private readonly FakeEditorDialogs _dialogs = new();

    private string Recent => Path.Combine(_root, "recent.txt");

    private string Preferences => Path.Combine(_root, "preferences.json");

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
        foreach (var game in _games.Where(Directory.Exists))
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [Fact]
    public Task The_first_run_offers_to_create_or_open() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = Build(out var editor);
            var window = Show(provider);

            Assert.Null(editor.Workspace);
            Assert.True(editor.Start.IsFirstRun);
            Assert.Contains("No projects yet", Texts(window));
            AvaloniaTestHost.Screenshot(window, "start-first-run");

            var game = NewGame();
            _dialogs.Folder = game;
            AssertStartWindow(window);
            await editor.Start.OpenFolderCommand.ExecuteAsync();
            AvaloniaTestHost.Pump();

            Assert.Equal(game, editor.Workspace!.Projects.ProjectPath);
            Assert.Equal(new Size(1440, 900), window.ClientSize);
            Assert.True(window.CanResize);
            Assert.Equal(1024, window.MinWidth);

            await editor.CloseProjectAsync();
            AvaloniaTestHost.Pump();
            AssertStartWindow(window);
            window.Close();
        });

    [Fact]
    public Task Recent_projects_are_listed_newest_first_and_searched() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var older = NewGame();
            var newer = NewGame();
            Remember((newer, DateTime.Now), (older, DateTime.Now.AddDays(-30)));
            using var provider = Build(out var editor);
            var window = Show(provider);
            var start = editor.Start;

            Assert.Equal([newer, older], start.Projects.Select(static row => row.Path));
            Assert.Equal(newer, start.Selected!.Path);
            Assert.StartsWith("Today, ", start.Projects[0].Opened, StringComparison.Ordinal);
            AvaloniaTestHost.Screenshot(window, "start-recent");

            start.Search = Path.GetFileName(older);
            Assert.Equal(older, Assert.Single(start.Projects).Path);
            start.Search = "no such game";
            Assert.Empty(start.Projects);
            start.Search = string.Empty;
            AvaloniaTestHost.Pump();

            // Arrows move from the search box and Enter opens the selected project.
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            Assert.Equal(older, start.Selected!.Path);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await Until(() => editor.Workspace is { IsBusy: false });

            Assert.Equal(older, editor.Workspace!.Projects.ProjectPath);
            window.Close();
        });

    [Fact]
    public Task A_missing_folder_can_be_located_or_removed() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var moved = NewGame();
            var gone = Path.Combine(_root, "gone");
            var lost = Path.Combine(_root, "lost");
            Remember((gone, DateTime.Now), (lost, DateTime.Now.AddDays(-1)));
            using var provider = Build(out var editor);
            var window = Show(provider);
            var start = editor.Start;

            Assert.All(start.Projects, static row => Assert.True(row.IsMissing));
            Assert.Contains("Folder not found", Texts(window));
            AvaloniaTestHost.Screenshot(window, "start-missing");

            // Opening a missing one does nothing.
            await start.OpenCommand.ExecuteAsync();
            Assert.Null(editor.Workspace);

            Press(window, "Remove lost");
            Assert.Equal(gone, Assert.Single(start.Projects).Path);
            Assert.DoesNotContain(lost, File.ReadAllText(Recent), StringComparison.Ordinal);

            _dialogs.Folder = moved;
            Press(window, "Locate gone");
            await Until(() => editor.Workspace is { IsBusy: false } && start.Projects.Count == 1);

            Assert.Equal(moved, editor.Workspace!.Projects.ProjectPath);
            Assert.Equal(moved, Assert.Single(start.Projects).Path);
            window.Close();
        });

    [Fact]
    public Task A_folder_that_is_not_a_project_stays_on_the_start_screen_with_the_reason() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var broken = Directory.CreateDirectory(Path.Combine(_root, "broken")).FullName;
            File.WriteAllText(Path.Combine(broken, "game.json"), "not json");
            using var provider = Build(out var editor);
            var window = Show(provider);

            Assert.False(await editor.OpenProjectAsync(broken, TestContext.Current.CancellationToken));

            Assert.Null(editor.Workspace);
            Assert.Contains(broken, editor.Start.Error, StringComparison.Ordinal);
            Assert.Contains(editor.Start.Error, Texts(window));
            Assert.Empty(editor.Start.Projects);

            Assert.True(await editor.OpenProjectAsync(NewGame(), TestContext.Current.CancellationToken));
            Assert.Null(editor.Start.Error);
            window.Close();
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_last_project_opens_at_startup_only_when_asked_for(bool asked) =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var game = NewGame();
            Remember((game, DateTime.Now));
            using (var first = Build(out var before))
            {
                Assert.False(before.Start.OpenLastProject);
                before.Start.OpenLastProject = asked;
            }

            using var provider = Build(out var editor);
            await editor.StartAsync(null);

            Assert.Equal(asked ? game : null, editor.Workspace?.Projects.ProjectPath);
        });

    [Fact]
    public Task A_project_on_the_command_line_is_opened() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var game = NewGame();
            using var provider = Build(out var editor);

            await editor.StartAsync(game);

            Assert.Equal(game, editor.Workspace!.Projects.ProjectPath);
        });

    [Fact]
    public Task Switching_projects_builds_a_new_workspace_and_open_returns_to_the_list() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var one = NewGame();
            var two = NewGame();
            using var provider = Build(out var editor);
            var window = Show(provider);
            await editor.OpenProjectAsync(one, ct);
            var first = editor.Workspace!;
            first.ApplyEdit(EditorTestData.LocalizationEdit());

            // Cancelling keeps the project with its changes.
            _dialogs.ConfirmResult = false;
            Assert.False(await editor.OpenProjectAsync(two, ct));
            await first.Projects.OpenProjectCommand.ExecuteAsync();
            Assert.Same(first, editor.Workspace);

            _dialogs.ConfirmResult = true;
            Assert.True(await editor.OpenProjectAsync(two, ct));
            var second = editor.Workspace!;
            Assert.NotSame(first, second);
            Assert.False(second.Checking.IsDirty);
            Assert.Equal(two, second.Projects.ProjectPath);

            await second.Projects.OpenProjectCommand.ExecuteAsync();

            Assert.Null(editor.Workspace);
            Assert.Equal([two, one], editor.Start.Projects.Select(static row => row.Path));
            window.Close();
        });

    [Fact]
    public Task An_agent_reads_the_start_screen_before_a_project_is_open() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = NewGame();
            var other = Path.Combine(_root, Path.GetFileName(game));
            Remember((game, DateTime.Now), (other, DateTime.Now.AddDays(-1)));
            var dialogs = new EditorAgentDialogs();
            using var provider = EditorComposition.Build(Options(), dialogs);
            var editor = provider.GetRequiredService<EditorViewModel>();
            var window = Show(provider);
            var agent = new EditorAgent(window, editor, dialogs);

            var shown = await agent.SnapshotAsync(ct);

            Assert.Null(shown.State.Project);
            var names = shown.Controls.Select(static control => control.Name).ToList();
            Assert.Contains("New project", names);
            Assert.Contains("Open folder", names);
            Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());

            var opened = await agent.OpenAsync(game, ct);
            Assert.Equal(game, opened.State.Project);
            window.Close();
        });

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 1500 && !done(); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
            AvaloniaTestHost.Pump();
        }

        Assert.True(done());
    }

    private static void Press(Window window, string name)
    {
        AvaloniaTestHost.Pump();
        var button = window
            .GetVisualDescendants()
            .OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == name);
        button.Command!.Execute(button.CommandParameter);
        AvaloniaTestHost.Pump();
    }

    private static List<string?> Texts(Window window)
    {
        AvaloniaTestHost.Pump();
        return
        [
            .. window
                .GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(static block => block.IsEffectivelyVisible)
                .Select(static block => block.Text),
        ];
    }

    private static void AssertStartWindow(ShellWindow window)
    {
        Assert.Equal(new Size(720, 478), window.ClientSize);
        Assert.False(window.CanResize);
    }

    private static ShellWindow Show(ServiceProvider provider)
    {
        var window = provider.GetRequiredService<ShellWindow>();
        window.Show();
        AvaloniaTestHost.Pump();
        return window;
    }

    private string NewGame()
    {
        var game = Path.TrimEndingDirectorySeparator(Path.GetFullPath(StarterGameCopy.Create()));
        _games.Add(game);
        return game;
    }

    private void Remember(params (string Path, DateTime Opened)[] projects) =>
        File.WriteAllLines(Recent, projects.Select(static item => $"{item.Opened:o}\t{item.Path}"));

    private EditorShellOptions Options() =>
        new()
        {
            ValidationDebounce = TimeSpan.Zero,
            RecentProjectsFile = Recent,
            PreferencesFile = Preferences,
        };

    private ServiceProvider Build(out EditorViewModel editor)
    {
        var provider = EditorComposition.Build(Options(), _dialogs);
        editor = provider.GetRequiredService<EditorViewModel>();
        return provider;
    }
}
