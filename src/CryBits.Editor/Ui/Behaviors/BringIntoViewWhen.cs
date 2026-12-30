using Avalonia;
using Avalonia.Controls;

namespace CryBits.Editor.Ui.Behaviors;

/// <summary>Scrolls to a control when it becomes the chosen one.</summary>
public static class BringIntoViewWhen
{
    /// <summary>Whether the control is the chosen one.</summary>
    public static readonly AttachedProperty<bool> ChosenProperty = AvaloniaProperty.RegisterAttached<Control, bool>(
        "Chosen",
        typeof(BringIntoViewWhen)
    );

    static BringIntoViewWhen()
    {
        ChosenProperty.Changed.AddClassHandler<Control>(
            static (control, e) =>
            {
                if (e.GetNewValue<bool>())
                {
                    // Its whole height first, so its top ends at the top of the view when it fits.
                    control.BringIntoView(new Rect(0, 0, control.Bounds.Width, control.Bounds.Height));
                }
            }
        );
    }

    /// <summary>Reads <see cref="ChosenProperty"/>.</summary>
    public static bool GetChosen(Control control) => control.GetValue(ChosenProperty);

    /// <summary>Writes <see cref="ChosenProperty"/>.</summary>
    public static void SetChosen(Control control, bool value) => control.SetValue(ChosenProperty, value);
}
