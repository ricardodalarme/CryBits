using CryBits.Client.Input;

namespace CryBits.Client.Tests.Input;

/// <summary>The per-frame action state and edge contract.</summary>
public sealed class InputStateTests
{
    [Fact]
    public void Sample_ComputesPressedAndReleasedAcrossFrames()
    {
        var state = new InputState(InputActionMap.Parse("Attack = Q"));

        state.Sample(new InputSample([InputControl.Q]));
        Assert.True(state.IsDown(InputAction.Attack));
        Assert.True(state.WasPressed(InputAction.Attack));
        Assert.False(state.WasReleased(InputAction.Attack));

        state.Sample(new InputSample([InputControl.Q]));
        Assert.True(state.IsDown(InputAction.Attack));
        Assert.False(state.WasPressed(InputAction.Attack));

        state.Sample(InputSample.Empty);
        Assert.False(state.IsDown(InputAction.Attack));
        Assert.False(state.WasPressed(InputAction.Attack));
        Assert.True(state.WasReleased(InputAction.Attack));
    }

    [Fact]
    public void TheFirstSample_TreatsAHeldControlAsPressed()
    {
        var state = new InputState(InputActionMap.Parse("Attack = Q"));

        state.Sample(new InputSample([InputControl.Q]));

        Assert.True(state.WasPressed(InputAction.Attack));
    }

    [Fact]
    public void QueriesNeverChangeTheEdges()
    {
        var state = new InputState(InputActionMap.Parse("Attack = Q"));
        state.Sample(new InputSample([InputControl.Q]));

        for (var i = 0; i < 10; i++)
        {
            Assert.True(state.IsDown(InputAction.Attack));
            Assert.True(state.WasPressed(InputAction.Attack));
        }

        Assert.Equal(1, state.SampleCount);
    }

    [Fact]
    public void SetMap_KeepsAHoldAndClearsTheEdges()
    {
        var state = new InputState(InputActionMap.Parse("Attack = Q"));
        state.Sample(new InputSample([InputControl.Q]));

        state.SetMap(InputActionMap.Parse("Attack = E"));

        Assert.False(state.IsDown(InputAction.Attack));
        Assert.False(state.WasPressed(InputAction.Attack));
        Assert.False(state.WasReleased(InputAction.Attack));

        state.Sample(new InputSample([InputControl.E]));
        Assert.True(state.IsDown(InputAction.Attack));
        Assert.True(state.WasPressed(InputAction.Attack));
    }

    [Fact]
    public void SetMap_ResolvesTheLastSampleWithTheNewBinding()
    {
        var state = new InputState(InputActionMap.Parse("Attack = Q"));
        state.Sample(new InputSample([InputControl.E]));

        state.SetMap(InputActionMap.Parse("Attack = E"));

        Assert.True(state.IsDown(InputAction.Attack));
        Assert.False(state.WasPressed(InputAction.Attack));
    }

    [Fact]
    public void SetMap_AcceptsABindingReloadWithoutNewSamples()
    {
        var state = new InputState(InputActionMap.Empty);
        state.Sample(new InputSample([InputControl.Q]));

        state.SetMap(InputActionMap.Parse("Attack = Q"));

        Assert.False(state.WasPressed(InputAction.Attack));
        Assert.True(state.IsDown(InputAction.Attack));
    }

    [Fact]
    public void MapDeadzone_GatesTheAnalogBindings()
    {
        var state = new InputState(
            InputActionMap.Parse(
                """
                deadzone = 0.2
                MoveUp = GamepadLeftStickUp
                """
            )
        );

        state.Sample(new InputSample([], leftStickY: 0.1f));
        Assert.False(state.IsDown(InputAction.MoveUp));

        state.Sample(new InputSample([], leftStickY: 0.3f));
        Assert.True(state.WasPressed(InputAction.MoveUp));
    }

    [Fact]
    public void PointerAndWheelMirrorTheLastSample()
    {
        var state = new InputState(InputActionMap.Empty);

        state.Sample(new InputSample([], mouseX: 120, mouseY: -4, wheelDelta: 3));

        Assert.Equal(120, state.MouseX);
        Assert.Equal(-4, state.MouseY);
        Assert.Equal(3, state.WheelDelta);
        Assert.Equal(1, state.SampleCount);
    }

    [Fact]
    public void AnUnboundAction_IsNeverActive()
    {
        var state = new InputState(InputActionMap.Empty);
        state.Sample(new InputSample([InputControl.W, InputControl.MouseLeft]));

        Assert.False(state.IsDown(InputAction.MoveUp));
        Assert.False(state.WasPressed(InputAction.Attack));
        Assert.False(state.WasReleased(InputAction.Attack));
    }

    [Fact]
    public void WheelMotionProducesEdgesAcrossFrames()
    {
        var state = new InputState(
            InputActionMap.Parse(
                """
                Menu = MouseWheelUp
                Inventory = MouseWheelDown
                """
            )
        );

        state.Sample(new InputSample([], wheelDelta: 1));
        Assert.True(state.WasPressed(InputAction.Menu));
        Assert.False(state.IsDown(InputAction.Inventory));

        state.Sample(InputSample.Empty);
        Assert.False(state.IsDown(InputAction.Menu));
        Assert.True(state.WasReleased(InputAction.Menu));

        state.Sample(new InputSample([], wheelDelta: 1));
        Assert.True(state.WasPressed(InputAction.Menu));

        state.Sample(new InputSample([], wheelDelta: -1));
        Assert.True(state.WasPressed(InputAction.Inventory));
        Assert.True(state.WasReleased(InputAction.Menu));
    }

    [Fact]
    public void AnOutOfRangeAction_IsNeverActiveAndDoesNotShiftWrap()
    {
        var state = new InputState(InputActionMap.Empty);
        state.Sample(new InputSample([InputControl.W]));

        Assert.False(state.IsDown(new InputAction("Unknown")));
        Assert.False(state.WasPressed(new InputAction("Unknown")));
        Assert.False(state.WasReleased(new InputAction("Unknown")));
    }
}
