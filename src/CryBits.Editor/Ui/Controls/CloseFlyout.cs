using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace CryBits.Editor.Ui.Controls;

/// <summary>Closes the flyout a button sits in once it is clicked.</summary>
internal static class CloseFlyout
{
    public static readonly AttachedProperty<bool> OnClickProperty = AvaloniaProperty.RegisterAttached<Button, bool>(
        "OnClick",
        typeof(CloseFlyout)
    );

    static CloseFlyout()
    {
        OnClickProperty.Changed.AddClassHandler<Button>(
            static (button, change) =>
            {
                button.Click -= Close;
                if (change.NewValue is true)
                {
                    button.Click += Close;
                }
            }
        );
    }

    public static bool GetOnClick(Button button) => button.GetValue(OnClickProperty);

    public static void SetOnClick(Button button, bool value) => button.SetValue(OnClickProperty, value);

    // Posted, so that the command still runs while the button is in the tree.
    private static void Close(object? sender, RoutedEventArgs e)
    {
        var popup = (sender as ILogical)?.FindLogicalAncestorOfType<Popup>();
        Dispatcher.UIThread.Post(() => popup?.Close());
    }
}
