using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace CryBits.Editor.Ui.Behaviors;

/// <summary>Runs a command when Enter is pressed in a text box, or the box is left.</summary>
public static class CommitOnEnterOrLeave
{
    /// <summary>The command.</summary>
    public static readonly AttachedProperty<ICommand?> CommandProperty = AvaloniaProperty.RegisterAttached<
        TextBox,
        ICommand?
    >("Command", typeof(CommitOnEnterOrLeave));

    static CommitOnEnterOrLeave()
    {
        CommandProperty.Changed.AddClassHandler<TextBox>(
            static (box, _) =>
            {
                box.KeyDown -= OnKeyDown;
                box.LostFocus -= OnLostFocus;
                box.KeyDown += OnKeyDown;
                box.LostFocus += OnLostFocus;
            }
        );
    }

    /// <summary>Reads <see cref="CommandProperty"/>.</summary>
    public static ICommand? GetCommand(TextBox box) => box.GetValue(CommandProperty);

    /// <summary>Writes <see cref="CommandProperty"/>.</summary>
    public static void SetCommand(TextBox box, ICommand? value) => box.SetValue(CommandProperty, value);

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            Run(box);
            e.Handled = true;
        }
    }

    private static void OnLostFocus(object? sender, RoutedEventArgs e) => Run((TextBox)sender!);

    private static void Run(TextBox box)
    {
        if (GetCommand(box) is { } command && command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}
