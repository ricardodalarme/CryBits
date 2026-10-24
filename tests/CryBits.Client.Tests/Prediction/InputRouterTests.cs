using CryBits.Client.Runtime.Input;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Client.Tests.Prediction;

/// <summary>The input router's focus suppression contract.</summary>
public sealed class InputRouterTests
{
    [Fact]
    public void Capture_WhileTheUiIsFocused_ReturnsAnEmptyFrame()
    {
        var focus = new MutableUiFocusSource(focused: true);
        var router = new InputRouter(focus);
        router.SetMove(Direction.Right, MovementMode.Run);
        router.SetAttackPressed();
        router.SetHotbarPressed(2);

        InputFrame frame = router.Capture();

        Assert.True(frame.IsEmpty);
        Assert.True(router.IsSuppressed);
        Assert.Equal(Direction.Right, router.MoveDirection);
    }

    [Fact]
    public void Capture_AfterTheUiReleasesFocus_ResumesHeldMovement()
    {
        var focus = new MutableUiFocusSource(focused: true);
        var router = new InputRouter(focus);
        router.SetMove(Direction.Up, MovementMode.Walk);
        router.Capture();

        focus.IsUiFocused = false;
        InputFrame frame = router.Capture();

        Assert.Equal(Direction.Up, frame.MoveDirection);
        Assert.Equal(MovementMode.Walk, frame.MoveMode);
        Assert.False(frame.AttackPressed);
    }

    [Fact]
    public void Capture_DropsOneShotsLatchedWhileTheUiHadFocus()
    {
        var focus = new MutableUiFocusSource(focused: true);
        var router = new InputRouter(focus);
        router.SetAttackPressed();
        router.SetHotbarPressed(1);
        router.Capture();

        focus.IsUiFocused = false;
        InputFrame frame = router.Capture();

        Assert.False(frame.AttackPressed);
        Assert.Null(frame.UseHotbarSlot);
    }

    [Fact]
    public void Capture_ConsumesOneShotsExactlyOnce()
    {
        var router = new InputRouter(new MutableUiFocusSource());
        router.SetAttackPressed();
        router.SetHotbarPressed(4);
        router.SetItemPressed(7);

        InputFrame first = router.Capture();
        InputFrame second = router.Capture();

        Assert.True(first.AttackPressed);
        Assert.Equal(4, first.UseHotbarSlot);
        Assert.Equal(7, first.UseItemSlot);
        Assert.False(second.AttackPressed);
        Assert.Null(second.UseHotbarSlot);
        Assert.Null(second.UseItemSlot);
    }

    [Fact]
    public void SetMove_RejectsNonCardinalDirectionsAndUndefinedModes()
    {
        var router = new InputRouter(new MutableUiFocusSource());

        Assert.Throws<ArgumentOutOfRangeException>(() => router.SetMove(Direction.None, MovementMode.Walk));
        Assert.Throws<ArgumentOutOfRangeException>(() => router.SetMove(Direction.Left, (MovementMode)9));
    }

    [Fact]
    public void SetHotbarAndItem_RejectNegativeSlots()
    {
        var router = new InputRouter(new MutableUiFocusSource());

        Assert.Throws<ArgumentOutOfRangeException>(() => router.SetHotbarPressed(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => router.SetItemPressed(-1));
    }

    [Fact]
    public void Clear_DropsHeldStateAndOneShots()
    {
        var router = new InputRouter(new MutableUiFocusSource());
        router.SetMove(Direction.Down, MovementMode.Run);
        router.SetAttackPressed();

        router.Clear();

        Assert.Null(router.MoveDirection);
        Assert.Equal(MovementMode.Walk, router.MoveMode);
        Assert.True(router.Capture().IsEmpty);
    }

    [Fact]
    public void Constructor_RejectsAMissingFocusSource()
    {
        Assert.Throws<ArgumentNullException>(() => new InputRouter(null!));
    }
}
