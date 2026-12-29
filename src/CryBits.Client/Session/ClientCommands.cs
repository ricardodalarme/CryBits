using System.Buffers;
using CryBits.Client.Commands;
using CryBits.Client.Connection;
using CryBits.Client.Replication;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;

namespace CryBits.Client.Session;

/// <summary>
/// The session's outgoing connection: live check, command framing, sequences, prediction bookkeeping and
/// the small interface each feature's sender uses. The server decides every command.
/// </summary>
public sealed class ClientCommands : IClientCommandConnection
{
    private readonly ClientLink _link;
    private readonly ClientSession _session;
    private readonly ClientRuntime _runtime;
    private readonly ClientUiLocalPlayer _localPlayer;
    private readonly ISessionModules _modules;
    private readonly MoveInputHistory _moves;
    private readonly FrameSequence _commandSequences = new(initialSequence: 1);

    internal ClientCommands(
        ClientLink link,
        ClientSession session,
        ClientRuntime runtime,
        ClientUiLocalPlayer localPlayer,
        ISessionModules modules,
        MoveInputHistory moves
    )
    {
        _link = link;
        _session = session;
        _runtime = runtime;
        _localPlayer = localPlayer;
        _modules = modules;
        _moves = moves;
    }

    /// <summary>The number of module commands that could not be encoded or sent.</summary>
    public long ModuleCommandFailures { get; private set; }

    /// <inheritdoc />
    public bool IsLive => _session.CanSendCommands && _link.Connection is not null;

    /// <inheritdoc />
    public uint? LocalWireId =>
        !_localPlayer.Key.IsEmpty && _runtime.Synchronizer.World.TryGet(_localPlayer.Key, out var local)
            ? local.WireId.Value
            : null;

    /// <inheritdoc />
    public uint? WireIdOf(EntityKey key) =>
        _runtime.Synchronizer.World.TryGet(key, out var entity) ? entity.WireId.Value : null;

    /// <inheritdoc />
    public uint NextSequence() => _commandSequences.Next(MessageChannel.Commands);

    /// <inheritdoc />
    public ValueTask SendFramedAsync(ChannelKind channel, ReadOnlyMemory<byte> framed, CancellationToken ct)
    {
        if (!IsLive)
        {
            throw new InvalidOperationException("The session is not active; commands cannot be sent.");
        }

        return _link.Connection!.SendFramedAsync(channel, framed, ct);
    }

    /// <inheritdoc />
    public byte[] TrackMove(uint sequence, PendingCommand command, ReadOnlySpan<byte> framed)
    {
        _runtime.Prediction?.Predict(command);
        return _moves.Add(sequence, framed.ToArray());
    }

    /// <inheritdoc />
    public void ForgetMove(uint sequence)
    {
        _moves.Remove(sequence);
        _runtime.Prediction?.Reject(sequence);
    }

    /// <inheritdoc />
    public async Task<ClientCommandResult> SendModuleCommandAsync<T>(T command, CancellationToken ct = default)
        where T : struct
    {
        try
        {
            if (!IsLive)
            {
                return ClientCommandResult.Fail("The session is not live.");
            }

            if (LocalWireId is not { } wireId)
            {
                return ClientCommandResult.Fail("The session has no placed local player yet.");
            }

            if (!_modules.TryEncodeCommand(typeof(T), command, out var contract, out var payload))
            {
                return ClientCommandResult.Fail("The module command could not be encoded.");
            }

            var sequence = _commandSequences.Next(MessageChannel.Commands);
            var message = new ModuleCommand(wireId, sequence, contract, payload);
            var body = new ArrayBufferWriter<byte>(64);
            if (!MessageRegistry.TryWrite(MessageIds.ModuleCommand, message, body))
            {
                return ClientCommandResult.Fail("The module command could not be written.");
            }

            if (body.WrittenCount > FrameCodec.GetMaxPayloadLength(MessageChannel.Commands))
            {
                return ClientCommandResult.Fail("The module command is too large to send.");
            }

            var framed = new ArrayBufferWriter<byte>(FrameCodec.StreamHeaderLength + body.WrittenCount);
            FrameCodec.Write(
                framed,
                FrameCodec.CreateHeader(
                    MessageIds.ModuleCommand,
                    FrameFlags.None,
                    MessageChannel.Commands,
                    sequence,
                    body.WrittenSpan
                ),
                body.WrittenSpan
            );

            await _link
                .Connection!.SendFramedAsync(ChannelKind.Commands, framed.WrittenMemory, ct)
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
        {
            return ClientCommandResult.Fail("The module command could not be sent: " + exception.Message);
        }
    }

    /// <inheritdoc />
    public void SendModuleCommand<T>(T command)
        where T : struct => _ = SendModuleCommandObservedAsync(command);

    /// <inheritdoc />
    public Task<ClientCommandResult> SendTargetAsync<T>(
        EntityKey target,
        Func<EntityHandle, T> create,
        CancellationToken ct
    )
        where T : struct =>
        _runtime.Synchronizer.World.TryGet(target, out var entity)
            ? SendModuleCommandAsync(create(Alias(entity)), ct)
            : Task.FromResult(ClientCommandResult.Fail("That is no longer there."));

    /// <inheritdoc />
    public async Task<ClientCommandResult> SendControlAsync<T>(ushort messageId, T message, CancellationToken ct)
        where T : struct
    {
        if (!IsLive)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        try
        {
            await _link.SendAsync(messageId, message, ct).ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <inheritdoc />
    public ValueTask SendCommandFrameAsync(ReadOnlyMemory<byte> framed, CancellationToken ct)
    {
        if (!IsLive)
        {
            throw new InvalidOperationException("The session is not active; commands cannot be sent.");
        }

        return _link.Connection!.SendFramedAsync(ChannelKind.Commands, framed, ct);
    }

    private async Task SendModuleCommandObservedAsync<T>(T command)
        where T : struct
    {
        ClientCommandResult result;
        try
        {
            result = await SendModuleCommandAsync(command).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            result = ClientCommandResult.Fail(exception.Message);
        }

        if (!result.Succeeded)
        {
            ModuleCommandFailures++;
            System.Diagnostics.Debug.WriteLine("A module command failed: " + (result.Error ?? "unknown error"));
        }
    }

    // Commands name other entities by the session's alias; the server turns it back into the entity.
    private static EntityHandle Alias(ReplicaEntity entity) => new(entity.WireId.Value, 1);
}
