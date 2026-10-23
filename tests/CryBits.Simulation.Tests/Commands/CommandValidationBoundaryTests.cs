using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Simulation.Tests.Commands;

/// <summary>
/// Verifies the ingress boundary between a rejected command value and the rejection fact it produces:
/// a single catchable exception type carrying a structured reason, and one conversion to the event the
/// simulation enqueues.
/// </summary>
public sealed class CommandValidationBoundaryTests
{
    private static readonly EntityHandle Actor = new(3, 1);
    private static readonly Tick Tick = new(777);

    /// <summary>The rejection echoes the actor, the sequence, the reason, and the tick unchanged.</summary>
    [Fact]
    public void A_rejection_preserves_the_command_identity_and_reason()
    {
        var exception = Assert.Throws<CommandValidationException>(
            () => new MoveCommand(Actor, 0, Direction.Up, MovementMode.Walk));

        var rejection = CommandValidation.ToRejection(exception, Actor, sequence: 0, Tick);

        Assert.Equal(Actor, rejection.Actor);
        Assert.Equal(0u, rejection.Sequence);
        Assert.Equal(CommandRejectionReason.InvalidSequence, rejection.Reason);
        Assert.Equal(Tick, rejection.Tick);
    }

    /// <summary>A range failure keeps its own reason instead of collapsing into one generic code.</summary>
    [Fact]
    public void A_range_failure_reports_out_of_range()
    {
        var exception = Assert.Throws<CommandValidationException>(
            () => new UseItemCommand(Actor, 5, -1));

        var rejection = CommandValidation.ToRejection(exception, Actor, sequence: 5, Tick);

        Assert.Equal(CommandRejectionReason.OutOfRange, rejection.Reason);
        Assert.Equal(5u, rejection.Sequence);
    }

    /// <summary>
    /// Ingress may have no usable identity when decoding fails, and a rejection is the one place where
    /// the absent handle and the zero sequence are legal.
    /// </summary>
    [Fact]
    public void A_rejection_can_carry_the_absent_identity()
    {
        var exception = new CommandValidationException(CommandRejectionReason.InvalidMessage, "unusable body.");

        var rejection = CommandValidation.ToRejection(exception, EntityHandle.None, sequence: 0, Tick);

        Assert.Equal(EntityHandle.None, rejection.Actor);
        Assert.Equal(0u, rejection.Sequence);
        Assert.Equal(CommandRejectionReason.InvalidMessage, rejection.Reason);
    }

    /// <summary>The conversion never fabricates a rejection from nothing.</summary>
    [Fact]
    public void A_null_exception_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(
            () => CommandValidation.ToRejection(null!, Actor, sequence: 1, Tick));
    }

    /// <summary>Every reason the boundary can raise survives the conversion unchanged.</summary>
    [Fact]
    public void Every_reason_survives_the_ingress_conversion()
    {
        foreach (var reason in Enum.GetValues<CommandRejectionReason>())
        {
            var exception = new CommandValidationException(reason, reason.ToString());

            var rejection = CommandValidation.ToRejection(exception, Actor, sequence: 3, Tick);

            Assert.Equal(reason, rejection.Reason);
            Assert.Equal(3u, rejection.Sequence);
            Assert.Equal(Actor, rejection.Actor);
            Assert.Equal(Tick, rejection.Tick);
        }
    }

    /// <summary>
    /// The structured failure is a plain exception, not an argument exception: ingress catches exactly
    /// this type and must not swallow unrelated argument faults from the rest of the pipeline.
    /// </summary>
    [Fact]
    public void The_validation_failure_is_not_an_argument_exception()
    {
        var exception = new CommandValidationException(CommandRejectionReason.InvalidSequence, "zero sequence.");

        Assert.False(typeof(ArgumentException).IsAssignableFrom(exception.GetType()));
        Assert.Equal(CommandRejectionReason.InvalidSequence, exception.Reason);
        Assert.Equal("zero sequence.", exception.Message);
    }

    /// <summary>A wrapped decoding failure keeps both the reason and the inner cause.</summary>
    [Fact]
    public void A_wrapped_failure_keeps_the_inner_cause()
    {
        var inner = new InvalidOperationException("decoder refused the body.");

        var exception = new CommandValidationException(
            CommandRejectionReason.InvalidMessage,
            "the decoded body is unusable.",
            inner);

        Assert.Equal(CommandRejectionReason.InvalidMessage, exception.Reason);
        Assert.Same(inner, exception.InnerException);
    }
}
