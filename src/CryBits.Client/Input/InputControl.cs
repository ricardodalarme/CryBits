namespace CryBits.Client.Input;

/// <summary>
/// One physical control a binding may name, across keyboard, mouse, and gamepad.
/// </summary>
/// <remarks>
/// <para>
/// This enum is the neutral vocabulary between a backend and an action map. A keyboard key, a mouse
/// button, a gamepad button, and a signed stick direction are all controls, so a binding file never
/// needs device-specific sections.
/// </para>
/// <para>
/// Numeric values are a stable contract: the low values are stored as bits in
/// <see cref="InputSample"/> and the names are parsed from binding files. Never renumber a value.
/// Stick directions and triggers are derived from analog axes rather than bits; see
/// <see cref="InputControlExtensions.IsAxis"/>.
/// </para>
/// </remarks>
public enum InputControl
{
    /// <summary>No control. A binding file never names this value.</summary>
    None = 0,

    /// <summary>The A key.</summary>
    A = 1,

    /// <summary>The B key.</summary>
    B = 2,

    /// <summary>The C key.</summary>
    C = 3,

    /// <summary>The D key.</summary>
    D = 4,

    /// <summary>The E key.</summary>
    E = 5,

    /// <summary>The F key.</summary>
    F = 6,

    /// <summary>The G key.</summary>
    G = 7,

    /// <summary>The H key.</summary>
    H = 8,

    /// <summary>The I key.</summary>
    I = 9,

    /// <summary>The J key.</summary>
    J = 10,

    /// <summary>The K key.</summary>
    K = 11,

    /// <summary>The L key.</summary>
    L = 12,

    /// <summary>The M key.</summary>
    M = 13,

    /// <summary>The N key.</summary>
    N = 14,

    /// <summary>The O key.</summary>
    O = 15,

    /// <summary>The P key.</summary>
    P = 16,

    /// <summary>The Q key.</summary>
    Q = 17,

    /// <summary>The R key.</summary>
    R = 18,

    /// <summary>The S key.</summary>
    S = 19,

    /// <summary>The T key.</summary>
    T = 20,

    /// <summary>The U key.</summary>
    U = 21,

    /// <summary>The V key.</summary>
    V = 22,

    /// <summary>The W key.</summary>
    W = 23,

    /// <summary>The X key.</summary>
    X = 24,

    /// <summary>The Y key.</summary>
    Y = 25,

    /// <summary>The Z key.</summary>
    Z = 26,

    /// <summary>The 0 key.</summary>
    Digit0 = 27,

    /// <summary>The 1 key.</summary>
    Digit1 = 28,

    /// <summary>The 2 key.</summary>
    Digit2 = 29,

    /// <summary>The 3 key.</summary>
    Digit3 = 30,

    /// <summary>The 4 key.</summary>
    Digit4 = 31,

    /// <summary>The 5 key.</summary>
    Digit5 = 32,

    /// <summary>The 6 key.</summary>
    Digit6 = 33,

    /// <summary>The 7 key.</summary>
    Digit7 = 34,

    /// <summary>The 8 key.</summary>
    Digit8 = 35,

    /// <summary>The 9 key.</summary>
    Digit9 = 36,

    /// <summary>The Escape key.</summary>
    Escape = 37,

    /// <summary>The Enter key.</summary>
    Enter = 38,

    /// <summary>The Tab key.</summary>
    Tab = 39,

    /// <summary>The space bar.</summary>
    Space = 40,

    /// <summary>The Backspace key.</summary>
    Backspace = 41,

    /// <summary>Either Shift key.</summary>
    Shift = 42,

    /// <summary>Either Control key.</summary>
    Control = 43,

    /// <summary>Either Alt key.</summary>
    Alt = 44,

    /// <summary>The up arrow key.</summary>
    ArrowUp = 45,

    /// <summary>The down arrow key.</summary>
    ArrowDown = 46,

    /// <summary>The left arrow key.</summary>
    ArrowLeft = 47,

    /// <summary>The right arrow key.</summary>
    ArrowRight = 48,

    /// <summary>The F1 key.</summary>
    F1 = 49,

    /// <summary>The F2 key.</summary>
    F2 = 50,

    /// <summary>The F3 key.</summary>
    F3 = 51,

    /// <summary>The F4 key.</summary>
    F4 = 52,

    /// <summary>The F5 key.</summary>
    F5 = 53,

    /// <summary>The F6 key.</summary>
    F6 = 54,

    /// <summary>The F7 key.</summary>
    F7 = 55,

    /// <summary>The F8 key.</summary>
    F8 = 56,

    /// <summary>The F9 key.</summary>
    F9 = 57,

    /// <summary>The F10 key.</summary>
    F10 = 58,

    /// <summary>The F11 key.</summary>
    F11 = 59,

    /// <summary>The F12 key.</summary>
    F12 = 60,

    /// <summary>The primary mouse button.</summary>
    MouseLeft = 61,

    /// <summary>The secondary mouse button.</summary>
    MouseRight = 62,

    /// <summary>The middle mouse button.</summary>
    MouseMiddle = 63,

    /// <summary>One wheel notch forward.</summary>
    MouseWheelUp = 64,

    /// <summary>One wheel notch backward.</summary>
    MouseWheelDown = 65,

    /// <summary>The gamepad south face button.</summary>
    GamepadA = 66,

    /// <summary>The gamepad east face button.</summary>
    GamepadB = 67,

    /// <summary>The gamepad west face button.</summary>
    GamepadX = 68,

    /// <summary>The gamepad north face button.</summary>
    GamepadY = 69,

    /// <summary>The gamepad Back/View button.</summary>
    GamepadBack = 70,

    /// <summary>The gamepad Start/Menu button.</summary>
    GamepadStart = 71,

    /// <summary>The gamepad d-pad up direction.</summary>
    GamepadDpadUp = 72,

    /// <summary>The gamepad d-pad down direction.</summary>
    GamepadDpadDown = 73,

    /// <summary>The gamepad d-pad left direction.</summary>
    GamepadDpadLeft = 74,

    /// <summary>The gamepad d-pad right direction.</summary>
    GamepadDpadRight = 75,

    /// <summary>The gamepad left shoulder button.</summary>
    GamepadShoulderLeft = 76,

    /// <summary>The gamepad right shoulder button.</summary>
    GamepadShoulderRight = 77,

    /// <summary>The gamepad left stick click.</summary>
    GamepadStickLeft = 78,

    /// <summary>The gamepad right stick click.</summary>
    GamepadStickRight = 79,

    /// <summary>The gamepad left stick pushed up.</summary>
    GamepadLeftStickUp = 80,

    /// <summary>The gamepad left stick pushed down.</summary>
    GamepadLeftStickDown = 81,

    /// <summary>The gamepad left stick pushed left.</summary>
    GamepadLeftStickLeft = 82,

    /// <summary>The gamepad left stick pushed right.</summary>
    GamepadLeftStickRight = 83,

    /// <summary>The gamepad right stick pushed up.</summary>
    GamepadRightStickUp = 84,

    /// <summary>The gamepad right stick pushed down.</summary>
    GamepadRightStickDown = 85,

    /// <summary>The gamepad right stick pushed left.</summary>
    GamepadRightStickLeft = 86,

    /// <summary>The gamepad right stick pushed right.</summary>
    GamepadRightStickRight = 87,

    /// <summary>The gamepad left analog trigger.</summary>
    GamepadTriggerLeft = 88,

    /// <summary>The gamepad right analog trigger.</summary>
    GamepadTriggerRight = 89,

    /// <summary>The gamepad Guide/Home button.</summary>
    GamepadGuide = 90,
}

/// <summary>Queries and parsing for <see cref="InputControl"/>.</summary>
public static class InputControlExtensions
{
    /// <summary>Returns whether a control is a signed direction or a trigger read from an analog axis.</summary>
    /// <param name="control">The control to test.</param>
    /// <returns><see langword="true"/> for a stick direction or a trigger.</returns>
    public static bool IsAxis(this InputControl control) =>
        control
            is InputControl.GamepadLeftStickUp
                or InputControl.GamepadLeftStickDown
                or InputControl.GamepadLeftStickLeft
                or InputControl.GamepadLeftStickRight
                or InputControl.GamepadRightStickUp
                or InputControl.GamepadRightStickDown
                or InputControl.GamepadRightStickLeft
                or InputControl.GamepadRightStickRight
                or InputControl.GamepadTriggerLeft
                or InputControl.GamepadTriggerRight;

    /// <summary>Returns whether a control is derived from the wheel delta rather than a button bit.</summary>
    /// <param name="control">The control to test.</param>
    /// <returns><see langword="true"/> for either wheel direction.</returns>
    public static bool IsWheel(this InputControl control) =>
        control is InputControl.MouseWheelUp or InputControl.MouseWheelDown;

    /// <summary>Converts a control to the name a binding file uses.</summary>
    /// <param name="control">The control to format.</param>
    /// <returns>The enum name, which is the canonical binding name.</returns>
    public static string ToBindingName(this InputControl control) => control.ToString();

    /// <summary>Parses a binding-file control name.</summary>
    /// <param name="name">The name to parse.</param>
    /// <param name="control">The parsed control, or <see cref="InputControl.None"/>.</param>
    /// <returns><see langword="true"/> when the name is a defined control or alias.</returns>
    /// <remarks>
    /// Parsing is case-insensitive and accepts a few short aliases for the common names a player
    /// writes by hand: <c>Up</c>, <c>Down</c>, <c>Left</c>, <c>Right</c>, <c>Esc</c>, <c>Return</c>,
    /// <c>Ctrl</c>, and the numbered mouse buttons.
    /// </remarks>
    public static bool TryParse(string? name, out InputControl control)
    {
        control = InputControl.None;

        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var trimmed = name.Trim();

        if (char.IsAsciiDigit(trimmed[0]) || trimmed[0] is '-' or '+')
        {
            return false;
        }

        switch (trimmed.ToUpperInvariant())
        {
            case "UP":
                control = InputControl.ArrowUp;
                return true;
            case "DOWN":
                control = InputControl.ArrowDown;
                return true;
            case "LEFT":
                control = InputControl.ArrowLeft;
                return true;
            case "RIGHT":
                control = InputControl.ArrowRight;
                return true;
            case "ESC":
                control = InputControl.Escape;
                return true;
            case "RETURN":
                control = InputControl.Enter;
                return true;
            case "CTRL":
                control = InputControl.Control;
                return true;
            case "MOUSE1":
                control = InputControl.MouseLeft;
                return true;
            case "MOUSE2":
                control = InputControl.MouseRight;
                return true;
            case "MOUSE3":
                control = InputControl.MouseMiddle;
                return true;
        }

        // Exact member-name matching: Enum.TryParse would also accept numeric values and combined
        // comma-separated names, which a binding file must never smuggle into one control.
        foreach (var candidate in Enum.GetValues<InputControl>())
        {
            if (string.Equals(candidate.ToString(), trimmed, StringComparison.OrdinalIgnoreCase))
            {
                if (candidate == InputControl.None)
                {
                    return false;
                }

                control = candidate;
                return true;
            }
        }

        return false;
    }
}
