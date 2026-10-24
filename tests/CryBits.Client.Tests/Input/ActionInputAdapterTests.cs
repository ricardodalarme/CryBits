using CryBits.Client.Runtime.Input;
using CryBits.Core.Math;
using CryBits.Input;
using CryBits.Simulation.Contracts.Components;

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
