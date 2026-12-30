using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CryBits.Editor.Panels.Definitions.Kinds;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// Stages the dialogue rows once an action on them is done: leaving a box, Enter, a choice or a click.
/// </summary>
internal static class CommitDialogue
{
    public static readonly AttachedProperty<DialogueDefinitionEditor?> EditorProperty =
        AvaloniaProperty.RegisterAttached<Control, DialogueDefinitionEditor?>("Editor", typeof(CommitDialogue));

    private static readonly AttachedProperty<bool> QueuedProperty = AvaloniaProperty.RegisterAttached<Control, bool>(
        "Queued",
        typeof(CommitDialogue)
    );

    static CommitDialogue()
    {
        EditorProperty.Changed.AddClassHandler<Control>(
            static (view, change) =>
            {
                view.RemoveHandler(InputElement.LostFocusEvent, OnEvent);
                view.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
                view.RemoveHandler(SelectingItemsControl.SelectionChangedEvent, OnEvent);
                view.RemoveHandler(Button.ClickEvent, OnEvent);
                if (change.NewValue is not null)
                {
                    view.AddHandler(InputElement.LostFocusEvent, OnEvent);
                    view.AddHandler(InputElement.KeyDownEvent, OnKeyDown);
                    view.AddHandler(SelectingItemsControl.SelectionChangedEvent, OnEvent);
                    view.AddHandler(Button.ClickEvent, OnEvent);
                }
            }
        );
    }

    public static DialogueDefinitionEditor? GetEditor(Control view) => view.GetValue(EditorProperty);

    public static void SetEditor(Control view, DialogueDefinitionEditor? value) => view.SetValue(EditorProperty, value);

    private static void OnEvent(object? sender, RoutedEventArgs e) => Schedule((Control)sender!);

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.Source is TextBox)
        {
            e.Handled = true;
            Schedule((Control)sender!);
        }
    }

    // After the bound row has taken the control's new value.
    private static void Schedule(Control view)
    {
        if (view.GetValue(QueuedProperty))
        {
            return;
        }

        view.SetValue(QueuedProperty, true);
        Dispatcher.UIThread.Post(
            () =>
            {
                view.SetValue(QueuedProperty, false);
                if (GetEditor(view) is { } editor && !editor.IsApplying)
                {
                    editor.CommitPending();
                }
            },
            DispatcherPriority.Background
        );
    }
}
