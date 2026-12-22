using CryBits.Client.Commands;
using CryBits.Core.Math;
using CryBits.Client.Input;
using CryBits.Contracts.Components;

namespace CryBits.Client.Tests.Input;

/// <summary>The seam between neutral action state and the focus-aware router.</summary>
public sealed class ActionInputAdapterTests
{
    [Fact]
    public void Apply_SetsHeldMovementAndRun()
    {
        InputRouter router = NewRouter(out _);
        var state = new InputState(InputActionMap.Default);
        var adapter = new ActionInputAdapter(router, state);

        state.Sample(new InputSample([InputControl.W, InputControl.Shift]));
        adapter.Apply();

        Assert.Equal(Direction.Up, router.MoveDirection);
        Assert.Equal(MovementMode.Run, router.MoveMode);

        state.Sample(InputSample.Empty);
        adapter.Apply();

        Assert.Null(router.MoveDirection);
        Assert.Equal(MovementMode.Walk, router.MoveMode);
    }

    [Fact]
    public void Apply_ResolvesMovementWithAFixedPriority()
    {
        var state = new InputState(InputActionMap.Default);
        var adapter = new ActionInputAdapter(NewRouter(out _), state);

        state.Sample(new InputSample([InputControl.D, InputControl.W]));
        adapter.Apply();

        Assert.Equal(Direction.Up, adapter.Router.MoveDirection);
    }

    [Fact]
    public void Apply_LatchesAttackAndHotbar()
    {
        var state = new InputState(InputActionMap.Default);
        var adapter = new ActionInputAdapter(NewRouter(out _), state);

        state.Sample(new InputSample([InputControl.MouseLeft, InputControl.Digit3]));
        adapter.Apply();

        InputFrame frame = adapter.Router.Capture();
        Assert.True(frame.AttackPressed);
        Assert.Equal(2, frame.UseHotbarSlot);
    }

    [Fact]
    public void Apply_LatchesEveryHotbarSlotAndNoItemSlot()
    {
        var state = new InputState(InputActionMap.Default);
        var adapter = new ActionInputAdapter(NewRouter(out _), state);
        InputControl[] digits =
        [
            InputControl.Digit1,
            InputControl.Digit2,
            InputControl.Digit3,
            InputControl.Digit4,
            InputControl.Digit5,
            InputControl.Digit6,
            InputControl.Digit7,
            InputControl.Digit8,
            InputControl.Digit9,
            InputControl.Digit0,
        ];

        for (var slot = 0; slot < digits.Length; slot++)
        {
            state.Sample(new InputSample([digits[slot]]));
            adapter.Apply();
            InputFrame frame = adapter.Router.Capture();

            Assert.Equal(slot, frame.UseHotbarSlot);
            Assert.Null(frame.UseItemSlot);
            Assert.False(frame.AttackPressed);
        }

        state.Sample(InputSample.Empty);
        adapter.Apply();
        InputFrame idle = adapter.Router.Capture();
        Assert.Null(idle.UseHotbarSlot);
        Assert.Null(idle.UseItemSlot);
    }

    [Fact]
    public void Apply_WhileSuppressed_DoesNotLatchAFocusFlipAttack()
    {
        InputRouter router = NewRouter(out MutableUiFocusSource focus);
        var state = new InputState(InputActionMap.Default);
        var adapter = new ActionInputAdapter(router, state);
        focus.IsUiFocused = true;

        state.Sample(new InputSample([InputControl.MouseLeft, InputControl.Digit2]));
        adapter.Apply();

        // Focus is lost between Apply and Capture: nothing was latched for the suppressed frame.
        focus.IsUiFocused = false;
        InputFrame frame = router.Capture();

        Assert.False(frame.AttackPressed);
        Assert.Null(frame.UseHotbarSlot);
        Assert.True(router.MoveDirection is null);
    }

    [Fact]
    public void Apply_IsIdempotentWithinOneSample()
    {
        var state = new InputState(InputActionMap.Default);
        var adapter = new ActionInputAdapter(NewRouter(out _), state);

        state.Sample(new InputSample([InputControl.MouseLeft, InputControl.Digit1]));
        adapter.Apply();
        adapter.Apply();

        InputFrame first = adapter.Router.Capture();
        InputFrame second = adapter.Router.Capture();

        Assert.True(first.AttackPressed);
        Assert.Equal(0, first.UseHotbarSlot);
        Assert.False(second.AttackPressed);
        Assert.Null(second.UseHotbarSlot);
    }

    [Fact]
    public void Apply_WhileTheUiIsFocused_IsSuppressedByTheRouter()
    {
        InputRouter router = NewRouter(out MutableUiFocusSource focus);
        var state = new InputState(InputActionMap.Default);
        var adapter = new ActionInputAdapter(router, state);
        focus.IsUiFocused = true;

        state.Sample(new InputSample([InputControl.W, InputControl.MouseLeft]));
        adapter.Apply();
        InputFrame suppressed = router.Capture();

        Assert.True(suppressed.IsEmpty);
        Assert.Equal(Direction.Up, router.MoveDirection);

        focus.IsUiFocused = false;
        state.Sample(new InputSample([InputControl.W]));
        adapter.Apply();
        InputFrame resumed = router.Capture();

        Assert.Equal(Direction.Up, resumed.MoveDirection);
        Assert.False(resumed.AttackPressed);
    }

    [Fact]
    public void Apply_BeforeTheFirstSample_LeavesTheRouterIdle()
    {
        InputRouter router = NewRouter(out _);
        var adapter = new ActionInputAdapter(router, new InputState(InputActionMap.Default));

        adapter.Apply();

        Assert.True(router.Capture().IsEmpty);
    }

    [Fact]
    public void Apply_ReappliesMovementOnEveryNewSample()
    {
        var state = new InputState(InputActionMap.Default);
        var adapter = new ActionInputAdapter(NewRouter(out _), state);

        state.Sample(new InputSample([InputControl.D]));
        adapter.Apply();
        Assert.Equal(Direction.Right, adapter.Router.MoveDirection);

        state.Sample(new InputSample([InputControl.S]));
        adapter.Apply();
        Assert.Equal(Direction.Down, adapter.Router.MoveDirection);
    }

    [Fact]
    public void Constructor_RejectsNullDependencies()
    {
        InputRouter router = NewRouter(out _);
        var state = new InputState(InputActionMap.Default);

        Assert.Throws<ArgumentNullException>(() => new ActionInputAdapter(null!, state));
        Assert.Throws<ArgumentNullException>(() => new ActionInputAdapter(router, null!));
    }

    private static InputRouter NewRouter(out MutableUiFocusSource focus)
    {
        focus = new MutableUiFocusSource();
        return new InputRouter(focus);
    }
}
