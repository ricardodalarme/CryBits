using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CryBits.Editor.Panels.Definitions;

namespace CryBits.Editor.Tests;

/// <summary>Finds and uses the controls of the Definitions screen by the names agents see.</summary>
internal static class DefinitionScreen
{
    /// <summary>The shown control of one type with a name.</summary>
    public static T Named<T>(Visual root, string name)
        where T : Control =>
        root.GetVisualDescendants()
            .OfType<T>()
            .Single(control => control.IsEffectivelyVisible && AutomationProperties.GetName(control) == name);

    /// <summary>Writes a box and leaves it.</summary>
    public static void Type(Visual root, string name, string text)
    {
        var box = Named<TextBox>(root, name);
        box.Text = text;
        Leave(box);
    }

    /// <summary>Raises the focus loss that stages a typed value.</summary>
    public static void Leave(Control control)
    {
        control.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent) { OldFocusedElement = control });
        AvaloniaTestHost.Pump();
    }

    /// <summary>Runs the command of a button.</summary>
    public static void Press(Visual root, string name)
    {
        var button = Named<Button>(root, name);
        if (button is Nox.Avalonia.RuleActionButton)
        {
            // Acts in OnClick, which raising the event does not reach.
            ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(button)).Invoke();
        }
        else
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            button.Command?.Execute(button.CommandParameter);
        }
        AvaloniaTestHost.Pump();
    }

    /// <summary>The titles of the kinds in the tree, in order.</summary>
    public static IReadOnlyList<string> Kinds(DefinitionEditorViewModel module) =>
        [.. module.Tree.Groups.SelectMany(static group => group.Kinds).Select(static kind => kind.Title)];

    /// <summary>Chooses a kind in the tree.</summary>
    public static void ChooseKind(Visual root, DefinitionEditorViewModel module, string title)
    {
        var group = module.Tree.Groups.Single(candidate => candidate.Kinds.Any(kind => kind.Title == title));
        Named<ListBox>(root, $"{group.Title} kinds").SelectedItem = group.Kinds.Single(kind => kind.Title == title);
        AvaloniaTestHost.Pump();
    }
}
