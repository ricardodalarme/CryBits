using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.PropertyGrid.Controls;
using Avalonia.Threading;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Views;

/// <summary>
/// The Definitions module: generated definition forms and the dialogue node editor.
/// </summary>
public sealed partial class DefinitionModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public DefinitionModuleView()
    {
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<PropertyGrid>("DefinitionPropertyGrid") is { } grid)
        {
            PropertyGridEditors.Install(grid);
        }

        AddHandler(LostFocusEvent, OnDialogueLostFocus);
        AddHandler(KeyDownEvent, OnDialogueKeyDown);
        AddHandler(SelectingItemsControl.SelectionChangedEvent, OnDialogueSelectionChanged);
        AddHandler(Button.ClickEvent, OnDialogueClick);
    }

    private bool _commitQueued;

    private DefinitionEditorViewModel? Module => DataContext as DefinitionEditorViewModel;

    private void OnDialogueLostFocus(object? sender, RoutedEventArgs e)
    {
        if (Module is { IsDialogueKind: true })
        {
            ScheduleCommit();
        }
    }

    private void OnDialogueKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Module is not { IsDialogueKind: true } || e.Source is not TextBox)
        {
            return;
        }

        e.Handled = true;
        ScheduleCommit();
    }

    private void OnDialogueSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Module is { IsDialogueKind: true })
        {
            ScheduleCommit();
        }
    }

    private void OnDialogueClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (Module is { IsDialogueKind: true })
        {
            ScheduleCommit();
        }
    }

    private void ScheduleCommit()
    {
        if (_commitQueued)
        {
            return;
        }

        _commitQueued = true;
        // Let the bound row property receive the control's new value before staging the edit.
        Dispatcher.UIThread.Post(
            () =>
            {
                _commitQueued = false;
                if (Module is { IsDialogueKind: true } module && !module.DialogueForm.IsApplying)
                {
                    module.CommitActive();
                }
            },
            DispatcherPriority.Background);
    }
}
