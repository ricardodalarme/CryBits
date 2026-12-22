namespace CryBits.Client.Input;

/// <summary>
/// One control bound to one action.
/// </summary>
/// <remarks>
/// A binding is only a control: the action map owns which action it triggers and the deadzone applied
/// to analog controls. Keeping the binding this small lets the same value be parsed from a file, built
/// in a test, and round-tripped without losing information.
/// </remarks>
/// <param name="Control">The control that activates the action.</param>
public readonly record struct InputBinding(InputControl Control)
{
    /// <summary>Returns whether the control is an analog stick direction or a trigger.</summary>
    public bool IsAxis => Control.IsAxis();

    /// <summary>Returns whether the control is derived from the mouse wheel.</summary>
    public bool IsWheel => Control.IsWheel();
}
