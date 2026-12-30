using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Definitions;

namespace CryBits.Editor.Tests;

/// <summary>The references inside conditions and effects open the picker in events and dialogues.</summary>
public sealed class RuleListPickerTests
{
    [Fact]
    public Task A_dialogue_effect_picks_its_item() =>
        AvaloniaTestHost.RunAsync(() =>
        {
            Picks<DialogueDefinition>("Add dialogue choice", "Choice effect", "Give item");
            return Task.CompletedTask;
        });

    [Fact]
    public Task An_event_condition_picks_its_item() =>
        AvaloniaTestHost.RunAsync(() =>
        {
            Picks<EventDefinition>(null, "Page condition", "Has item");
            return Task.CompletedTask;
        });

    private static void Picks<T>(string? before, string list, string rule)
        where T : Definition<T>
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        using var session = new ProjectSession(baseSnapshot, new FakeContentStore { BaseSnapshot = baseSnapshot });
        using var module = new DefinitionEditorViewModel();
        var dialogs = new FakeEditorDialogs { Pick = EditorTestData.ItemId.Value.ToString("D") };
        module.Dialogs = dialogs;
        module.AttachSession(session);
        module.SelectedKind = ContentType.Of<T>();
        module.StartNew();
        var view = new DefinitionModuleView { DataContext = module };
        var window = new Window
        {
            Content = view,
            Width = 1440,
            Height = 900,
        };
        window.Show();
        AvaloniaTestHost.Pump();
        if (before is not null)
        {
            DefinitionScreen.Press(view, before);
        }

        var add = DefinitionScreen.Named<Button>(view, $"Add {list}");
        add.Flyout!.ShowAt(add);
        AvaloniaTestHost.Pump();
        DefinitionScreen.Press((Visual)((Flyout)add.Flyout).Content!, $"Add {list}: {rule}");

        var names = window
            .GetVisualDescendants()
            .OfType<Button>()
            .Select(AutomationProperties.GetName)
            .Where(name => name?.StartsWith(list, StringComparison.Ordinal) == true)
            .ToArray();
        // A new row names nothing yet, which is not a reference to something deleted.
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), static button =>
            button.Content is string shown && shown.StartsWith("Missing", StringComparison.Ordinal)
        );
        DefinitionScreen.Press(
            window,
            Assert.Single(names, name => name!.EndsWith(": choose", StringComparison.Ordinal))!
        );
        Assert.NotEmpty(dialogs.Offered);
        Assert.Contains(EditorTestData.ItemId.Value.ToString("D"), dialogs.Offered.Select(item => item.Id));
        window.Close();
        AvaloniaTestHost.Pump();
    }
}
