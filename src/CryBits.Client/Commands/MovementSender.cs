using System.Buffers;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Client.Commands;

/// <summary>Sends the local player's movement input one frame at a time.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class MovementSender(IClientCommandConnection connection)
{
    /// <summary>Sends the movement input of one tick.</summary>
    /// <param name="heading">The direction to walk, or <see cref="Heading.None"/> to stand.</param>
    /// <param name="run">Whether to run.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public async Task<ClientCommandResult> SendMoveAsync(
        Heading heading,
        bool run,
        CancellationToken cancellationToken = default
    )
    {
        if (!connection.IsLive)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (connection.LocalWireId is not { } wireId)
        {
            return ClientCommandResult.Fail("The session has no placed local player yet.");
        }

        var mode = run ? MovementMode.Run : MovementMode.Walk;
        var sequence = connection.NextSequence();
        var body = new ArrayBufferWriter<byte>(16);
        var framed = new ArrayBufferWriter<byte>(64);
        if (!MessageRegistry.TryWrite(MessageIds.Move, new Move(wireId, sequence, heading.Value, mode), body))
        {
            return ClientCommandResult.Fail("The move could not be encoded.");
        }

        FrameCodec.Write(
            framed,
            FrameCodec.CreateHeader(
                MessageIds.Move,
                FrameFlags.None,
                MessageChannel.Commands,
                sequence,
                body.WrittenSpan
            ),
            body.WrittenSpan
        );

        var bundle = connection.TrackMove(sequence, PendingCommand.Move(sequence, heading, mode), framed.WrittenSpan);

        try
        {
            await connection.SendFramedAsync(ChannelKind.Movement, bundle, cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            connection.ForgetMove(sequence);
            return ClientCommandResult.Fail("The move could not be sent: " + exception.Message);
        }
    }
}
