using CryBits.Client.Input;

namespace CryBits.Client.Tests.Input;

/// <summary>The neutral device snapshot.</summary>
public sealed class InputSampleTests
{
    [Fact]
    public void IsDown_ReadsThePressedControls()
    {
        var sample = new InputSample([InputControl.W, InputControl.GamepadA, InputControl.MouseLeft]);

        Assert.True(sample.IsDown(InputControl.W));
        Assert.True(sample.IsDown(InputControl.GamepadA));
        Assert.True(sample.IsDown(InputControl.MouseLeft));
        Assert.False(sample.IsDown(InputControl.Q));
        Assert.False(sample.IsDown(InputControl.None));
    }

    [Fact]
    public void IsDown_DerivesTheWheelFromTheDelta()
    {
        var forward = new InputSample([], wheelDelta: 2);
        var backward = new InputSample([], wheelDelta: -2);

        Assert.True(forward.IsDown(InputControl.MouseWheelUp));
        Assert.False(forward.IsDown(InputControl.MouseWheelDown));
        Assert.True(backward.IsDown(InputControl.MouseWheelDown));
        Assert.False(new InputSample([]).IsDown(InputControl.MouseWheelUp));
    }

    [Fact]
    public void IsDown_DoesNotReportAnalogControls()
    {
        var sample = new InputSample([InputControl.GamepadLeftStickUp], leftStickY: 1f);

        Assert.False(sample.IsDown(InputControl.GamepadLeftStickUp));
        Assert.True(sample.IsActive(InputControl.GamepadLeftStickUp));
    }

    [Fact]
    public void IsActive_AppliesTheDeadzone()
    {
        var below = new InputSample([], leftStickX: 0.1f);
        var above = new InputSample([], leftStickX: 0.3f);

        Assert.False(below.IsActive(InputControl.GamepadLeftStickRight, 0.2f));
        Assert.True(above.IsActive(InputControl.GamepadLeftStickRight, 0.2f));
        Assert.False(new InputSample([], leftStickX: -0.3f).IsActive(InputControl.GamepadLeftStickRight, 0.2f));
        Assert.True(new InputSample([], leftStickX: -0.3f).IsActive(InputControl.GamepadLeftStickLeft, 0.2f));
    }

    [Fact]
    public void IsActive_AppliesTheDeadzoneToTriggers()
    {
        var half = new InputSample([], leftTrigger: 0.5f);

        Assert.True(half.IsActive(InputControl.GamepadTriggerLeft, 0.4f));
        Assert.False(half.IsActive(InputControl.GamepadTriggerLeft, 0.6f));
    }

    [Fact]
    public void Constructor_ClampsAndSanitizesTheAnalogAxes()
    {
        var sample = new InputSample(
            [],
            leftStickX: 4f,
            leftStickY: float.NaN,
            rightStickX: -4f,
            rightTrigger: -0.5f,
            leftTrigger: float.PositiveInfinity
        );

        Assert.Equal(1f, sample.LeftStickX);
        Assert.Equal(0f, sample.LeftStickY);
        Assert.Equal(-1f, sample.RightStickX);
        Assert.Equal(0f, sample.RightTrigger);
        Assert.Equal(0f, sample.LeftTrigger);
    }

    [Fact]
    public void AxisMagnitude_ReportsTheSignedDirection()
    {
        var sample = new InputSample([], leftStickY: 0.75f, rightStickX: -0.25f);

        Assert.Equal(0.75f, sample.AxisMagnitude(InputControl.GamepadLeftStickUp));
        Assert.Equal(-0.75f, sample.AxisMagnitude(InputControl.GamepadLeftStickDown));
        Assert.Equal(0.25f, sample.AxisMagnitude(InputControl.GamepadRightStickLeft));
        Assert.Equal(-0.25f, sample.AxisMagnitude(InputControl.GamepadRightStickRight));
        Assert.Equal(0f, sample.AxisMagnitude(InputControl.GamepadA));
    }

    [Fact]
    public void Empty_HasNoInput()
    {
        var sample = InputSample.Empty;

        Assert.Equal(0, sample.MouseX);
        Assert.Equal(0, sample.WheelDelta);
        Assert.False(sample.IsDown(InputControl.Space));
    }

    [Fact]
    public void AnOutOfRangeControl_IsNeverDownAndDoesNotShiftWrap()
    {
        var sample = new InputSample([(InputControl)130, (InputControl)999]);

        Assert.False(sample.IsDown((InputControl)130));
        Assert.False(sample.IsDown((InputControl)999));
        Assert.False(sample.IsActive((InputControl)999));
    }
}
