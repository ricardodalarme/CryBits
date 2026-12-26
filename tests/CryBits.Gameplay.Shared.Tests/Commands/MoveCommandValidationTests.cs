using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Tests.Commands;

/// <summary>Movement is the one command with its own constructor checks.</summary>
public sealed class MoveCommandValidationTests
{
    private static readonly EntityHandle Actor = new(3, 1);

    [Fact]
    public void A_move_keeps_its_actor_and_sequence()
    {
        var move = new MoveCommand(Actor, 42, (byte)17, MovementMode.Run);

        Assert.Equal(Actor, move.Actor);
        Assert.Equal(42u, move.Sequence);
    }

    [Fact]
    public void A_move_refuses_sequence_zero_no_actor_and_an_undefined_mode()
    {
        Refused(CommandRejectionReason.InvalidSequence, () => new MoveCommand(Actor, 0, (byte)17, MovementMode.Run));
        Refused(CommandRejectionReason.OutOfRange, () => new MoveCommand(EntityHandle.None, 1, (byte)17, MovementMode.Run));
        Refused(CommandRejectionReason.OutOfRange, () => new MoveCommand(Actor, 1, (byte)49, (MovementMode)2));
    }

    private static void Refused(CommandRejectionReason reason, Func<object> create) =>
        Assert.Equal(reason, Assert.Throws<CommandValidationException>(() => create()).Reason);
}
