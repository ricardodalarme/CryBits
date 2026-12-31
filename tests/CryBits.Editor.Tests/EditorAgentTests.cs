using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Editor.Panels.Agent;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The headless editor agent opens, clicks, types, chooses, saves and reports clear errors.</summary>
public sealed class EditorAgentTests
{
    [Fact]
    public Task A_typed_translation_is_staged_when_the_box_is_left() =>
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
                await agent.ChooseAsync("Modules", "Localization", ct);

                await agent.TypeAsync("Changed", "Translation", commit: false, ct);
                var left = await agent.ClickAsync("admin.ban.done", ct);

                Assert.True(left.State.Dirty);
                Assert.Contains(left.Controls, static c => c.Name == "Key list" && c.Value == "admin.ban.done");
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public Task An_agent_fills_in_a_dialog_and_yes_cannot_accept_an_empty_one() =>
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
                var maps = shell.Modules.OfType<MapEditorViewModel>().Single();
                var count = maps.Explorer.FilteredMaps.Count;

                dialogs.ConfirmNext = true;
                await agent.ClickAsync("New map", ct);
                Assert.Equal("New map", dialogs.Incomplete);
                Assert.False(dialogs.Host.IsOpen);
                dialogs.Clear();

                await agent.ClickAsync("New map", ct);
                await agent.TypeAsync("Cellar", "New map name", commit: false, ct);
                await agent.TypeAsync("12", "New map width", commit: true, ct);
                await agent.TypeAsync("9", "New map height", commit: true, ct);
                await agent.ClickAsync("Create", ct);
                dialogs.ConfirmNext = false;
                var asked = await agent.ClickAsync("New project", ct);
                Assert.Contains(asked.Controls, static c => c.Name == "Create" && c.Kind == "Button");
                await agent.ClickAsync("Cancel", ct);

                Assert.False(dialogs.Host.IsOpen);
                Assert.Equal(count + 1, maps.Explorer.FilteredMaps.Count);
                Assert.Equal((12, 9), (maps.Explorer.NewMapWidth, maps.Explorer.NewMapHeight));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public Task An_agent_changes_an_item_price_and_saves_the_project() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                var dialogs = new EditorAgentDialogs();
                using var provider = EditorComposition.Build(
                    new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                    dialogs
                );
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();
                var agent = new EditorAgent(window, editor, dialogs);

                var opened = await agent.OpenAsync(folder, TestContext.Current.CancellationToken);
                Assert.Equal(folder, opened.State.Project);
                // An agent reads names and values, never the type names behind them.
                Assert.DoesNotContain(opened.Controls, static c =>
                    $"{c.Text} {c.Value}" is var shown && (shown.Contains("Avalonia.") || shown.Contains(" { "))
                );
                var again = await agent.SnapshotAsync(TestContext.Current.CancellationToken);
                Assert.Equal(
                    opened.Controls.Select(static c => c.Name).Where(name => name is "Save" or "Open" or "Modules"),
                    again.Controls.Select(static c => c.Name).Where(name => name is "Save" or "Open" or "Modules")
                );

                await agent.ChooseAsync("Modules", "Definitions", TestContext.Current.CancellationToken);
                await agent.ClickAsync("Items", TestContext.Current.CancellationToken);
                await agent.ClickAsync("Health potion", TestContext.Current.CancellationToken);
                var typed = await agent.TypeAsync("42", "Price", commit: true, TestContext.Current.CancellationToken);
                Assert.True(typed.State.Dirty);
                Assert.Contains(typed.Controls, static c => c.Name == "Price" && c.Value == "42");
                var saved = await agent.ClickAsync("Save", TestContext.Current.CancellationToken);
                Assert.Equal("Saved.", saved.State.Status);
                Assert.False(saved.State.Dirty);

                var items = File.ReadAllText(Path.Combine(folder, "definitions", "items", "consumables.json"));
                Assert.Contains("\"price\": 42", items, StringComparison.Ordinal);

                var picture = agent.Picture();
                Assert.True(picture.Length > 10_000);
                Assert.Equal([0x89, 0x50, 0x4E, 0x47], picture[..4]);

                var ct = TestContext.Current.CancellationToken;
                Assert.StartsWith(
                    "not found:",
                    (
                        await Assert.ThrowsAsync<InvalidOperationException>(() =>
                            agent.ClickAsync("Does not exist", ct)
                        )
                    ).Message,
                    StringComparison.Ordinal
                );
                Assert.StartsWith(
                    "disabled:",
                    (await Assert.ThrowsAsync<InvalidOperationException>(() => agent.ClickAsync("Redo", ct))).Message,
                    StringComparison.Ordinal
                );
                Assert.StartsWith(
                    "hidden:",
                    (
                        await Assert.ThrowsAsync<InvalidOperationException>(() => agent.ClickAsync("Play output", ct))
                    ).Message,
                    StringComparison.Ordinal
                );

                window.Close();
                AvaloniaTestHost.Pump();
            }
            finally
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (IOException) { }
            }
        });

    [Fact]
    public Task A_new_events_typed_name_is_kept_when_its_trigger_is_chosen() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var folder = StarterGameCopy.Create();
            try
            {
                var dialogs = new EditorAgentDialogs();
                using var provider = EditorComposition.Build(
                    new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                    dialogs
                );
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();
                var agent = new EditorAgent(window, editor, dialogs);
                await agent.OpenAsync(folder, ct);
                await agent.ChooseAsync("Modules", "Definitions", ct);
                await agent.ClickAsync("Events", ct);
                await agent.ClickAsync("New definition", ct);

                await agent.TypeAsync("Cave scene", "Event name", commit: true, ct);
                var chosen = await agent.ChooseAsync("Page trigger", "3", ct);

                Assert.Contains(chosen.Controls, static c => c.Name == "Event name" && c.Value == "Cave scene");
                window.Close();
                AvaloniaTestHost.Pump();
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public Task Ctrl_Z_in_a_field_undoes_the_project_edit_and_leaves_it_clean() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                var dialogs = new EditorAgentDialogs();
                using var provider = EditorComposition.Build(
                    new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                    dialogs
                );
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();
                var agent = new EditorAgent(window, editor, dialogs);
                var ct = TestContext.Current.CancellationToken;
                await agent.OpenAsync(folder, ct);
                await agent.ChooseAsync("Modules", "Definitions", ct);
                await agent.ClickAsync("Items", ct);
                var chosen = await agent.ClickAsync("Health potion", ct);
                var price = chosen.Controls.Single(static c => c.Name == "Price").Value;
                await agent.TypeAsync("42", "Price", commit: true, ct);

                var undone = await agent.PressAsync("Ctrl+Z", ct: ct);

                Assert.False(undone.State.Dirty);
                Assert.Equal(price, undone.Controls.Single(static c => c.Name == "Price").Value);
                var redone = await agent.PressAsync("Ctrl+Y", ct: ct);
                Assert.Equal("42", redone.Controls.Single(static c => c.Name == "Price").Value);

                window.Close();
                AvaloniaTestHost.Pump();
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public Task Ctrl_Z_over_typed_text_undoes_what_was_typed_and_not_an_older_change() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                var dialogs = new EditorAgentDialogs();
                using var provider = EditorComposition.Build(
                    new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                    dialogs
                );
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();
                var agent = new EditorAgent(window, editor, dialogs);
                var ct = TestContext.Current.CancellationToken;
                await agent.OpenAsync(folder, ct);
                var shell = editor.Workspace!;
                await agent.ChooseAsync("Modules", "Definitions", ct);
                await agent.ClickAsync("Items", ct);
                await agent.ClickAsync("Health potion", ct);
                await agent.TypeAsync("42", "Price", commit: true, ct);
                var gold = await agent.ClickAsync("Aegis Scroll", ct);
                var goldPrice = gold.Controls.Single(static c => c.Name == "Price").Value;
                await agent.ClickAsync("Price", ct);
                await agent.TypeAsync("7", "Price", commit: false, ct);

                var undone = await agent.PressAsync("Ctrl+Z", ct: ct);

                Assert.Equal(goldPrice, undone.Controls.Single(static c => c.Name == "Price").Value);
                Assert.True(shell.RedoCommand.CanExecute(null));
                var potion = await agent.ClickAsync("Health potion", ct);
                Assert.Equal("42", potion.Controls.Single(static c => c.Name == "Price").Value);

                window.Close();
                AvaloniaTestHost.Pump();
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Theory]
    [InlineData("Items", "Health potion", "Price", "3000000000")]
    [InlineData("Items", "Health potion", "Price", "-5")]
    [InlineData("Items", "Health potion", "Price", "99999999999999999999999999999")]
    public Task A_number_that_does_not_fit_is_refused_with_a_message(
        string kind,
        string name,
        string field,
        string typed
    ) =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                var dialogs = new EditorAgentDialogs();
                using var provider = EditorComposition.Build(
                    new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                    dialogs
                );
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();
                var agent = new EditorAgent(window, editor, dialogs);
                var ct = TestContext.Current.CancellationToken;
                await agent.OpenAsync(folder, ct);
                var shell = editor.Workspace!;
                await agent.ChooseAsync("Modules", "Definitions", ct);
                await agent.ClickAsync(kind, ct);
                await agent.ClickAsync(name, ct);
                NumericUpDown Number() =>
                    window
                        .GetVisualDescendants()
                        .OfType<NumericUpDown>()
                        .Single(control => AutomationProperties.GetName(control) == field);
                var height = Number().Bounds.Height;

                var after = await agent.TypeAsync(typed, field, commit: true, ct);

                Assert.False(after.State.Dirty);
                var number = Number();
                // The message must not stretch the cell it was typed in; it sits behind a mark.
                Assert.Equal(height, number.Bounds.Height);
                Assert.Contains(number.GetVisualDescendants().OfType<Control>(), static mark =>
                    mark.Name == "PART_ErrorMark" && mark.IsEffectivelyVisible
                );
                Assert.Equal(typed, number.Text);
                Assert.StartsWith(
                    "Not saved. Enter a whole number",
                    Assert.Single(DataValidationErrors.GetErrors(number)!.Cast<object>()).ToString(),
                    StringComparison.Ordinal
                );
                Assert.StartsWith($"{field}: Not saved.", shell.StatusMessage, StringComparison.Ordinal);

                window.Close();
                AvaloniaTestHost.Pump();
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public Task Files_changed_by_another_program_are_read_again_unless_work_is_unsaved() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                var dialogs = new EditorAgentDialogs();
                using var provider = EditorComposition.Build(
                    new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                    dialogs
                );
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();
                var agent = new EditorAgent(window, editor, dialogs);
                var ct = TestContext.Current.CancellationToken;
                await agent.OpenAsync(folder, ct);
                var shell = editor.Workspace!;
                await agent.ChooseAsync("Modules", "Definitions", ct);
                await agent.ClickAsync("Items", ct);
                await agent.ClickAsync("Health potion", ct);
                var items = Path.Combine(folder, "definitions", "items", "consumables.json");
                void ChangePrice(int from, int to) =>
                    File.WriteAllText(
                        items,
                        File.ReadAllText(items)
                            .Replace($"\"price\": {from},", $"\"price\": {to},", StringComparison.Ordinal)
                    );

                ChangePrice(15, 99);
                await shell.Projects.ReloadIfChangedOutsideAsync(ct);
                var reloaded = await agent.SnapshotAsync(ct);
                Assert.Equal("99", reloaded.Controls.Single(static c => c.Name == "Price").Value);

                await agent.TypeAsync("42", "Price", commit: true, ct);
                ChangePrice(99, 7);
                await shell.Projects.ReloadIfChangedOutsideAsync(ct);
                var kept = await agent.SnapshotAsync(ct);
                Assert.Equal("42", kept.Controls.Single(static c => c.Name == "Price").Value);
                Assert.True(kept.State.Dirty);

                shell.Undo();
                window.Close();
                AvaloniaTestHost.Pump();
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });

    [Fact]
    public Task A_reference_is_chosen_with_the_keyboard_alone() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.CreateWithMiningModule();
            try
            {
                var dialogs = new EditorAgentDialogs();
                using var provider = EditorComposition.Build(
                    new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                    dialogs
                );
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();
                var agent = new EditorAgent(window, editor, dialogs);
                var ct = TestContext.Current.CancellationToken;
                await agent.OpenAsync(folder, ct);
                await agent.ChooseAsync("Modules", "Definitions", ct);
                await agent.ClickAsync("Ore", ct);
                await agent.ClickAsync("Copper ore", ct);
                await agent.ClickAsync("Required Level", ct);

                await agent.PressAsync("Tab", ct: ct);
                var open = await agent.PressAsync("Enter", ct: ct);
                Assert.Contains(open.Controls, static c => c.Name == "Choices");
                await agent.PressAsync("Down", ct: ct);
                await agent.PressAsync("Down", ct: ct);
                var chosen = await agent.PressAsync("Enter", ct: ct);

                Assert.True(chosen.State.Dirty);
                Assert.DoesNotContain(chosen.Controls, static c => c.Name == "Choices");
                Assert.True(chosen.Controls.Single(static c => c.Name == "Clear Drop").Enabled);

                window.Close();
                AvaloniaTestHost.Pump();
            }
            finally
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (IOException) { }
            }
        });

    [Fact]
    public Task An_agent_waits_for_text_that_appears_after_an_action() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var folder = StarterGameCopy.Create();
            try
            {
                var dialogs = new EditorAgentDialogs();
                using var provider = EditorComposition.Build(
                    new EditorShellOptions { ValidationDebounce = TimeSpan.FromMilliseconds(20) },
                    dialogs
                );
                var editor = provider.GetRequiredService<EditorViewModel>();
                var window = provider.GetRequiredService<ShellWindow>();
                window.Show();
                AvaloniaTestHost.Pump();
                var agent = new EditorAgent(window, editor, dialogs);
                await agent.OpenAsync(folder, TestContext.Current.CancellationToken);
                var snapshot = await agent.WaitForAsync(
                    null,
                    "Project opened.",
                    absent: false,
                    5,
                    TestContext.Current.CancellationToken
                );
                Assert.Contains(snapshot.Controls, static c =>
                    c.Text?.Contains("Project opened.", StringComparison.Ordinal) == true
                );
                await Assert.ThrowsAsync<TimeoutException>(() =>
                    agent.WaitForAsync(
                        null,
                        "Never shown here",
                        absent: false,
                        0.2,
                        TestContext.Current.CancellationToken
                    )
                );
                window.Close();
                AvaloniaTestHost.Pump();
            }
            finally
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (IOException) { }
            }
        });
}
