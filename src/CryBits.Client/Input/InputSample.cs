namespace CryBits.Client.Input;

/// <summary>
/// One neutral snapshot of every device a backend samples, taken once per frame.
/// </summary>
/// <remarks>
/// <para>
/// The sample is the only device-shaped value in the package. It carries pressed controls as a fixed
/// bitset, the mouse position and wheel delta, and the raw analog axes; it names no toolkit and no
/// MonoGame type, so a test, a replay, and a real backend all produce the same value.
/// </para>
/// <para>
/// Analog axes are stored raw and unsigned: a stick is in -1..1 and a trigger in 0..1, with +Y meaning
/// up. The action map applies the deadzone when it resolves an action, so the same sample can be used
/// by maps with different deadzones.
/// </para>
/// </remarks>
public readonly struct InputSample
{
    private const int BitsPerWord = 64;
    private const int WordCount = 2;

    private readonly ulong _bits0;
    private readonly ulong _bits1;

    /// <summary>Creates a sample from the currently pressed controls and the analog state.</summary>
    /// <param name="down">
    /// The pressed button controls. Wheel directions and analog controls are ignored here because they
    /// are derived from the scalar values below.
    /// </param>
    /// <param name="mouseX">The pointer X in window pixels.</param>
    /// <param name="mouseY">The pointer Y in window pixels.</param>
    /// <param name="wheelDelta">The wheel delta accumulated since the previous sample.</param>
    /// <param name="leftStickX">The left stick X in -1..1.</param>
    /// <param name="leftStickY">The left stick Y in -1..1, positive up.</param>
    /// <param name="rightStickX">The right stick X in -1..1.</param>
    /// <param name="rightStickY">The right stick Y in -1..1, positive up.</param>
    /// <param name="leftTrigger">The left trigger pressure in 0..1.</param>
    /// <param name="rightTrigger">The right trigger pressure in 0..1.</param>
    public InputSample(
        ReadOnlySpan<InputControl> down,
        int mouseX = 0,
        int mouseY = 0,
        int wheelDelta = 0,
        float leftStickX = 0f,
        float leftStickY = 0f,
        float rightStickX = 0f,
        float rightStickY = 0f,
        float leftTrigger = 0f,
        float rightTrigger = 0f
    )
    {
        ulong bits0 = 0;
        ulong bits1 = 0;

        foreach (var control in down)
        {
            if (control.IsAxis() || control.IsWheel())
            {
                continue;
            }

            var index = (int)control;
            if (index is > 0 and < BitsPerWord)
            {
                bits0 |= 1UL << index;
            }
            else if (index is >= BitsPerWord and < BitsPerWord * WordCount)
            {
                bits1 |= 1UL << (index - BitsPerWord);
            }
        }

        _bits0 = bits0;
        _bits1 = bits1;
        MouseX = mouseX;
        MouseY = mouseY;
        WheelDelta = wheelDelta;
        LeftStickX = Sanitize(leftStickX, 1f);
        LeftStickY = Sanitize(leftStickY, 1f);
        RightStickX = Sanitize(rightStickX, 1f);
        RightStickY = Sanitize(rightStickY, 1f);
        LeftTrigger = SanitizeTrigger(leftTrigger);
        RightTrigger = SanitizeTrigger(rightTrigger);
    }

    /// <summary>A sample with no controls, no wheel motion, and centered sticks.</summary>
    public static InputSample Empty { get; } = default;

    /// <summary>The pointer X in window pixels at the time of the sample.</summary>
    public int MouseX { get; }

    /// <summary>The pointer Y in window pixels at the time of the sample.</summary>
    public int MouseY { get; }

    /// <summary>The wheel delta accumulated since the previous sample.</summary>
    public int WheelDelta { get; }

    /// <summary>The left stick X in -1..1.</summary>
    public float LeftStickX { get; }

    /// <summary>The left stick Y in -1..1, positive up.</summary>
    public float LeftStickY { get; }

    /// <summary>The right stick X in -1..1.</summary>
    public float RightStickX { get; }

    /// <summary>The right stick Y in -1..1, positive up.</summary>
    public float RightStickY { get; }

    /// <summary>The left trigger pressure in 0..1.</summary>
    public float LeftTrigger { get; }

    /// <summary>The right trigger pressure in 0..1.</summary>
    public float RightTrigger { get; }

    /// <summary>Returns whether a button control is held in this sample.</summary>
    /// <param name="control">The control to test.</param>
    /// <returns>
    /// <see langword="true"/> for a held button, and for a wheel direction whose delta points that way.
    /// Always <see langword="false"/> for an analog stick direction or trigger; use
    /// <see cref="IsActive"/> for those.
    /// </returns>
    public bool IsDown(InputControl control)
    {
        var index = (int)control;

        if (index <= 0)
        {
            return false;
        }

        return control switch
        {
            InputControl.MouseWheelUp => WheelDelta > 0,
            InputControl.MouseWheelDown => WheelDelta < 0,
            _ when control.IsAxis() => false,
            _ when index < BitsPerWord => (_bits0 & (1UL << index)) != 0,
            _ when index < BitsPerWord * WordCount => (_bits1 & (1UL << (index - BitsPerWord))) != 0,
            _ => false,
        };
    }

    /// <summary>Returns whether a control is active, applying a deadzone to analog controls.</summary>
    /// <param name="control">The control to test.</param>
    /// <param name="deadzone">The analog deadzone in 0..1; a non-finite value is treated as zero.</param>
    /// <returns><see langword="true"/> when a button is held or an axis passes the deadzone.</returns>
    public bool IsActive(InputControl control, float deadzone = 0f)
    {
        if (!control.IsAxis())
        {
            return IsDown(control);
        }

        var threshold = float.IsFinite(deadzone) ? float.Clamp(deadzone, 0f, 1f) : 0f;

        return AxisMagnitude(control) > threshold;
    }

    /// <summary>Returns the signed magnitude of one analog control.</summary>
    /// <param name="control">A stick direction or trigger.</param>
    /// <returns>
    /// A value in 0..1 for a trigger and in -1..1 for a stick direction, where a direction is positive
    /// only on the side it names. A non-analog control returns zero.
    /// </returns>
    public float AxisMagnitude(InputControl control) =>
        control switch
        {
            InputControl.GamepadLeftStickUp => LeftStickY,
            InputControl.GamepadLeftStickDown => -LeftStickY,
            InputControl.GamepadLeftStickLeft => -LeftStickX,
            InputControl.GamepadLeftStickRight => LeftStickX,
            InputControl.GamepadRightStickUp => RightStickY,
            InputControl.GamepadRightStickDown => -RightStickY,
            InputControl.GamepadRightStickLeft => -RightStickX,
            InputControl.GamepadRightStickRight => RightStickX,
            InputControl.GamepadTriggerLeft => LeftTrigger,
            InputControl.GamepadTriggerRight => RightTrigger,
            _ => 0f,
        };

    private static float Sanitize(float value, float maximum)
    {
        if (!float.IsFinite(value))
        {
            return 0f;
        }

        return float.Clamp(value, -maximum, maximum);
    }

    private static float SanitizeTrigger(float value)
    {
        if (!float.IsFinite(value))
        {
            return 0f;
        }

        return float.Clamp(value, 0f, 1f);
    }
}
