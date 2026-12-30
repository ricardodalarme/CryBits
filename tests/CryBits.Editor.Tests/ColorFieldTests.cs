using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Editor.Panels.Agent;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Colours are edited in colour fields that keep what was written.</summary>
public sealed class ColorFieldTests
{
    [Fact]
    public Task A_colour_field_shows_without_changing_and_takes_a_typed_colour_with_alpha() =>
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
                await agent.ChooseAsync("Modules", "Definitions", ct);
                await agent.ClickAsync("Damage", ct);
                var shown = await agent.ClickAsync("Fire", ct);

                Assert.False(shown.State.Dirty);
                Assert.Contains(shown.Controls, static c => c.Name == "Color" && c.Value == "#FF7828");
                Assert.False(Field().IsAlphaEnabled);

                // Looking in the picker and closing it changes nothing.
                var swatch = Field()
                    .GetVisualDescendants()
                    .OfType<Button>()
                    .Single(static b => b.Name == "PART_Swatch");
                swatch.Flyout!.ShowAt(swatch);
                AvaloniaTestHost.Pump();
                swatch.Flyout.Hide();
                Assert.False((await agent.SnapshotAsync(ct)).State.Dirty);

                await agent.ClickAsync("NPCs", ct);
                var npc = await agent.ClickAsync("Meadow slime", ct);
                Assert.False(npc.State.Dirty);
                Assert.True(Field().IsAlphaEnabled);

                var typed = await agent.TypeAsync("#11223380", "Colour", commit: true, ct);
                Assert.True(typed.State.Dirty);
                Assert.Contains(typed.Controls, static c => c.Name == "Colour" && c.Value == "#11223380");
                await agent.ClickAsync("Save", ct);
                Assert.Contains(
                    "#11223380",
                    File.ReadAllText(Path.Combine(folder, "definitions", "npcs", "slime.json")),
                    StringComparison.Ordinal
                );

                EditorColorField Field() => Assert.Single(window!.GetVisualDescendants().OfType<EditorColorField>());
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        });
}
