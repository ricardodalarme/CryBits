using CryBits.Client.Commands;
using CryBits.Contracts.Movement.Free;

namespace CryBits.Client.Tests.Input;

public sealed class MovementInputTests
{
    [Fact]
    public void Keyboard_direction_wins_over_a_drifting_stick()
    {
        Assert.Equal(Heading.Right, MovementInput.ToHeading(1, 0, stickX: -1f));
        Assert.Equal(Heading.Down, MovementInput.ToHeading(0, 1));
    }

    [Fact]
    public void A_stick_inside_the_deadzone_stands_still()
    {
        Assert.Equal(Heading.None, MovementInput.ToHeading(0, 0, 0.1f, 0.1f));
        Assert.Equal(Heading.None, MovementInput.ToHeading(0, 0, float.NaN, 0.5f));
    }

    [Fact]
    public void A_stick_aims_in_any_direction_with_up_as_negative_y()
    {
        Assert.Equal(Heading.Right, MovementInput.ToHeading(0, 0, 1f, 0f));
        Assert.Equal(Heading.Up, MovementInput.ToHeading(0, 0, 0f, 1f));
        Assert.Equal(Heading.Down, MovementInput.ToHeading(0, 0, 0f, -1f));
        Assert.Equal(Heading.Left, MovementInput.ToHeading(0, 0, -1f, 0f));
        Assert.True(MovementInput.ToHeading(0, 0, 0.8f, 0.8f).Value > 1);
    }
}
