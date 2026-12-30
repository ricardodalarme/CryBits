using Avalonia;
using Avalonia.Controls;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>Hands the height a control was given to its view model, so that another can match it.</summary>
internal static class ReportHeight
{
    public static readonly AttachedProperty<Action<double>?> ToProperty = AvaloniaProperty.RegisterAttached<
        Control,
        Action<double>?
    >("To", typeof(ReportHeight));

    static ReportHeight()
    {
        ToProperty.Changed.AddClassHandler<Control>(static (control, _) => Report(control));
        Visual.BoundsProperty.Changed.AddClassHandler<Control>(static (control, _) => Report(control));
    }

    public static Action<double>? GetTo(Control control) => control.GetValue(ToProperty);

    public static void SetTo(Control control, Action<double>? value) => control.SetValue(ToProperty, value);

    private static void Report(Control control)
    {
        if (GetTo(control) is { } report && control.Bounds.Height > 0)
        {
            report(control.Bounds.Height);
        }
    }
}
