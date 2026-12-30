using Avalonia.Automation;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Spells;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Rendering;
using CryBits.Editor.Workspace;
using CryBits.Rendering.DrawLists;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The spell, weather and look previews draw what the game would, and move only when they should.</summary>
public sealed class ScenePreviewTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public Task A_spell_a_weather_and_the_looks_of_a_class_are_drawn() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            using var provider = EditorComposition.Build(new EditorShellOptions(), new FakeEditorDialogs());
            var editor = provider.GetRequiredService<EditorViewModel>();
            await editor.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<DefinitionEditorViewModel>().Single();
            shell.SelectedModule = module;
            var window = new ShellWindow
            {
                DataContext = editor,
                Width = 1440,
                Height = 900,
            };
            window.Show();

            foreach (
                var (kind, title, shot) in new[]
                {
                    (ContentType.Of<SpellDefinition>(), "Cast preview", "preview-spell"),
                    (ContentType.Of<WeatherDefinition>(), "Weather preview", "preview-weather"),
                    (ContentType.Of<ClassDefinition>(), "Look preview", "preview-looks"),
                }
            )
            {
                module.SelectedKind = kind;
                module.SelectedDefinition = module.Definitions.First();
                AvaloniaTestHost.Pump();
                var canvas = window
                    .GetVisualDescendants()
                    .OfType<MapCanvasControl>()
                    .Single(found => AutomationProperties.GetName(found) == title);
                var source = canvas.Source!;
                var before = source.BuildFrame(320, 200)!.DrawList.Commands;
                Assert.Equal(before, source.BuildFrame(320, 200)!.DrawList.Commands);

                await Task.Delay(500, TestContext.Current.CancellationToken);
                AvaloniaTestHost.Pump();

                var after = source.BuildFrame(320, 200)!.DrawList.Commands;
                Assert.NotEmpty(after.OfType<DrawSprite>());
                Assert.Equal(title != "Look preview", !before.SequenceEqual(after));
                AvaloniaTestHost.Screenshot(window, shot);
            }

            // An item with no look of its own has nothing to show.
            module.SelectedKind = ContentType.Of<ItemDefinition>();
            module.SelectedDefinition = module.Definitions.Single(entry => entry.Label == "Health potion");
            AvaloniaTestHost.Pump();
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<MapCanvasControl>(), canvas =>
                canvas.IsEffectivelyVisible && AutomationProperties.GetName(canvas) == "Look preview"
            );
            window.Close();
        });
}
