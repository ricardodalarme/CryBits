using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;

namespace CryBits.Client.Commands;

/// <summary>
/// The small connection a feature's sender uses: whether a command can go now, the local player's wire
/// identity, frame sequences, and the four kinds of frame the client sends.
/// </summary>
public interface IClientCommandConnection
{
    /// <summary>Whether the session is live and can send commands.</summary>
    bool IsLive { get; }

    /// <summary>The local player's wire entity id while it is placed in the replica, otherwise <see langword="null"/>.</summary>
    uint? LocalWireId { get; }

    /// <summary>The wire entity id of another replicated entity, or <see langword="null"/> when it is not there.</summary>
    /// <param name="key">The entity's durable key.</param>
    uint? WireIdOf(EntityKey key);

    /// <summary>Reserves the next frame sequence for the commands channel.</summary>
    uint NextSequence();

    /// <summary>Sends an already framed command on one channel.</summary>
    /// <param name="channel">The transport channel.</param>
    /// <param name="framed">The complete frame bytes.</param>
    /// <param name="ct">Cancels the send.</param>
    ValueTask SendFramedAsync(ChannelKind channel, ReadOnlyMemory<byte> framed, CancellationToken ct);

    /// <summary>Sends one module command of the local player.</summary>
    /// <typeparam name="T">The command type.</typeparam>
    /// <param name="command">The command value.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <returns>Success when the command was framed and sent.</returns>
    Task<ClientCommandResult> SendModuleCommandAsync<T>(T command, CancellationToken ct)
        where T : struct;

    /// <summary>Sends one module command and counts a failure instead of throwing.</summary>
    /// <typeparam name="T">The command type.</typeparam>
    /// <param name="command">The command value.</param>
    void SendModuleCommand<T>(T command)
        where T : struct;

    /// <summary>Sends one module command naming one entity of the replica.</summary>
    /// <typeparam name="T">The command type.</typeparam>
    /// <param name="target">The entity's durable key.</param>
    /// <param name="create">Builds the command from the entity's session alias.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <returns>Success when the command was framed and sent.</returns>
    Task<ClientCommandResult> SendTargetAsync<T>(EntityKey target, Func<EntityHandle, T> create, CancellationToken ct)
        where T : struct;

    /// <summary>Sends one control message.</summary>
    /// <typeparam name="T">The message type.</typeparam>
    /// <param name="messageId">The stable schema message id.</param>
    /// <param name="message">The message value.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <returns>Success when the message was sent.</returns>
    Task<ClientCommandResult> SendControlAsync<T>(ushort messageId, T message, CancellationToken ct)
        where T : struct;

    /// <summary>Records a predicted move and returns the unacknowledged move bundle to send.</summary>
    /// <param name="sequence">The move's frame sequence.</param>
    /// <param name="command">The predicted command.</param>
    /// <param name="framed">The complete move frame.</param>
    /// <returns>The bundle bytes for the movement channel.</returns>
    byte[] TrackMove(uint sequence, PendingCommand command, ReadOnlySpan<byte> framed);

    /// <summary>Forgets a move that could not be sent and drops its prediction.</summary>
    /// <param name="sequence">The move's frame sequence.</param>
    void ForgetMove(uint sequence);

    /// <summary>Sends an already framed command over the commands channel.</summary>
    /// <param name="framed">The complete frame bytes.</param>
    /// <param name="ct">Cancels the send.</param>
    ValueTask SendCommandFrameAsync(ReadOnlyMemory<byte> framed, CancellationToken ct);
}
