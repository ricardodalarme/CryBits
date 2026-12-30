using Avalonia;
using Avalonia.Controls;

namespace CryBits.Editor.Ui.Behaviors;

/// <summary>Focuses a text box with the caret at its end each time a number changes, such as after an insert.</summary>
public static class FocusAtEndWhen
{
    /// <summary>The number to watch.</summary>
    public static readonly AttachedProperty<int> ChangedProperty = AvaloniaProperty.RegisterAttached<TextBox, int>(
        "Changed",
        typeof(FocusAtEndWhen)
    );

    static FocusAtEndWhen()
    {
        ChangedProperty.Changed.AddClassHandler<TextBox>(
            static (box, e) =>
            {
                if (e.GetNewValue<int>() > 0)
                {
                    box.Focus();
                    box.CaretIndex = box.Text?.Length ?? 0;
                }
            }
        );
    }

    /// <summary>Reads <see cref="ChangedProperty"/>.</summary>
    public static int GetChanged(TextBox box) => box.GetValue(ChangedProperty);

    /// <summary>Writes <see cref="ChangedProperty"/>.</summary>
    public static void SetChanged(TextBox box, int value) => box.SetValue(ChangedProperty, value);
}
