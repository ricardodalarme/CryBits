using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>
/// Runs a command when a typed value is finished: Enter, leaving the box, or a shortcut such as save.
/// </summary>
internal static class CommitOnLeave
{
    public static readonly AttachedProperty<ICommand?> CommandProperty = AvaloniaProperty.RegisterAttached<
        Control,
        ICommand?
    >("Command", typeof(CommitOnLeave));

    static CommitOnLeave()
    {
        CommandProperty.Changed.AddClassHandler<Control>(
            static (box, change) =>
            {
                box.RemoveHandler(InputElement.LostFocusEvent, OnLostFocus);
                box.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
                if (change.NewValue is not null)
                {
                    box.AddHandler(InputElement.LostFocusEvent, OnLostFocus);
                    box.AddHandler(
                        InputElement.KeyDownEvent,
                        OnKeyDown,
                        RoutingStrategies.Bubble,
                        handledEventsToo: true
                    );
                }
            }
        );
    }

    public static ICommand? GetCommand(Control box) => box.GetValue(CommandProperty);

    public static void SetCommand(Control box, ICommand? value) => box.SetValue(CommandProperty, value);

    private static void OnLostFocus(object? sender, RoutedEventArgs e) => Run(sender);

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter || (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            Run(sender);
        }
    }

    private static void Run(object? sender)
    {
        if (sender is Control box && GetCommand(box) is { } command)
        {
            command.Execute(null);
        }
    }
}
