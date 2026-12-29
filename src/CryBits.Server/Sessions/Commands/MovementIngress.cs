using System.Buffers;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Metrics;
using CryBits.Simulation.Game;

namespace CryBits.Server.Sessions.Commands;

/// <summary>Validates and queues movement inputs for the zone tick boundary.</summary>
internal sealed class MovementIngress(
    ServerIngress ingress,
    IZoneTickSource zones,
    ICommandMessageDecoder decoder,
    ZoneActorIndex actors,
    IngressMetrics? metrics
)
{
    private readonly ServerIngress _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
    private readonly IZoneTickSource _zones = zones ?? throw new ArgumentNullException(nameof(zones));
    private readonly ICommandMessageDecoder _decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
    private readonly ZoneActorIndex _actors = actors ?? throw new ArgumentNullException(nameof(actors));
    private readonly IngressMetrics? _metrics = metrics;
    private const int MaxPendingMoveInputs = 8;

    /// <summary>The most movement inputs one message may repeat.</summary>
    private const int MaxMovementFrames = 4;

    /// <summary>Parses one unreliable movement bundle and queues each fresh input.</summary>
    /// <param name="command">The queued movement payload.</param>
    /// <param name="actor">The session that sent the bundle.</param>
    /// <param name="state">The session's ingress bookkeeping.</param>
    /// <param name="tick">The tick being drained.</param>
    /// <returns>Whether any fresh input was queued.</returns>
    internal CommandOutcome ProcessBundle(
        in SessionCommand command,
        SessionActor actor,
        SessionIngressState state,
        Tick tick
    )
    {
        ReadOnlySequence<byte> remaining = new(command.Payload);
        var aggregate = CommandOutcome.Ignored;
        var frames = 0;

        while (remaining.Length > 0)
        {
            // A repeated input costs no rate budget, so the number one message may carry is bounded.
            if (++frames > MaxMovementFrames)
            {
                _metrics?.DecodeFailed();
                return _ingress.Reject(
                    actor.Id,
                    EntityHandle.None,
                    0,
                    CommandRejectionReason.InvalidMessage,
                    tick,
                    decoded: false,
                    protocolCode: ProtocolErrorCode.BadFrame
                );
            }

            var frame = FrameCodec.ReadFirst(remaining, out var consumed);
            if (!frame.Success)
            {
                _metrics?.DecodeFailed();
                return _ingress.Reject(
                    actor.Id,
                    EntityHandle.None,
                    0,
                    CommandRejectionReason.InvalidMessage,
                    tick,
                    decoded: false,
                    protocolCode: ProtocolErrorCode.BadFrame
                );
            }

            remaining = consumed >= remaining.Length ? ReadOnlySequence<byte>.Empty : remaining.Slice(consumed);
            if (frame.Header.MessageId != MessageIds.Move || frame.Header.Channel != MessageChannel.Commands)
            {
                return _ingress.Reject(
                    actor.Id,
                    EntityHandle.None,
                    frame.Header.Sequence,
                    CommandRejectionReason.InvalidMessage,
                    tick,
                    decoded: false,
                    protocolCode: ProtocolErrorCode.UnknownMessage
                );
            }

            var moveHeader = frame.Header;
            var outcome = ProcessMove(in command, in moveHeader, frame.Payload, actor, state, tick);
            if (outcome == CommandOutcome.SessionInvalid)
            {
                return outcome;
            }

            if (outcome is CommandOutcome.Rejected or CommandOutcome.DecodeFailed)
            {
                return outcome;
            }

            if (outcome == CommandOutcome.Accepted)
            {
                aggregate = CommandOutcome.Accepted;
            }
        }

        return aggregate;
    }

    /// <summary>Validates and queues one movement input, ignoring already processed sequences.</summary>
    /// <param name="command">The enclosing queued payload.</param>
    /// <param name="header">The frame header.</param>
    /// <param name="payload">The frame payload.</param>
    /// <param name="actor">The acting session.</param>
    /// <param name="state">The session's ingress bookkeeping.</param>
    /// <param name="tick">The tick being drained.</param>
    /// <returns>The frame outcome.</returns>
    internal CommandOutcome ProcessMove(
        in SessionCommand command,
        in FrameHeader header,
        ReadOnlySequence<byte> payload,
        SessionActor actor,
        SessionIngressState state,
        Tick tick
    )
    {
        if (
            command.Channel is not (ChannelKind.Movement or ChannelKind.Commands)
            || header.Channel != MessageChannel.Commands
        )
        {
            return _ingress.Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.Unauthorized,
                tick,
                protocolCode: ProtocolErrorCode.BadFrame
            );
        }

        if (header.Sequence == 0)
        {
            return _ingress.Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.InvalidSequence,
                tick,
                protocolCode: ProtocolErrorCode.InvalidState
            );
        }

        if (actor.State != SessionState.Active || actor.Character is null)
        {
            _ingress.CloseSession(actor, SessionCloseReason.NotReady, "it sent a command outside the Active state");
            return CommandOutcome.SessionInvalid;
        }

        if (actor.Observer.Zone.IsEmpty || !_zones.TryGet(actor.Observer.Zone, out var plan))
        {
            _ingress.CloseSession(actor, SessionCloseReason.InternalError, "its observed zone is not simulated");
            return CommandOutcome.SessionInvalid;
        }

        if (
            !_actors.TryResolve(plan.Zone, tick, actor.Character.Key, out var handle)
            || !plan.Zone.World.Entities.IsAlive(handle)
        )
        {
            return _ingress.Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.InvalidState,
                tick,
                protocolCode: ProtocolErrorCode.InvalidState
            );
        }

        if (state.Movement.MoveZone != plan.Zone.Id)
        {
            state.Movement.MoveZone = plan.Zone.Id;
            state.Movement.LastMoveSequence = 0;
            state.Movement.PendingMoves.Clear();
        }

        if (
            state.Movement.LastMoveSequence != 0
            && unchecked((int)(header.Sequence - state.Movement.LastMoveSequence)) <= 0
        )
        {
            return CommandOutcome.Ignored;
        }

        if (!state.TryConsumeToken())
        {
            return _ingress.Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.RateLimited,
                tick
            );
        }

        var body =
            payload.IsEmpty ? ReadOnlyMemory<byte>.Empty
            : payload.IsSingleSegment ? payload.First
            : payload.ToArray();
        var decoded = new CommandFrame(
            actor.Id,
            plan.Zone.Id,
            handle,
            header.Sequence,
            header.Channel,
            header.MessageId,
            body
        );

        state.Movement.MoveScratch.Clear();
        CommandDecodeStatus status;
        try
        {
            status = _decoder.Decode(in decoded, state.Movement.MoveScratch);
        }
        catch (CommandValidationException exception)
        {
            state.Movement.MoveScratch.Clear();
            if (exception.Reason is CommandRejectionReason.Unauthorized or CommandRejectionReason.UnknownTarget)
            {
                state.Movement.LastMoveSequence = header.Sequence;
                _metrics?.Rejected(exception.Reason);
                return CommandOutcome.Ignored;
            }

            return _ingress.Reject(actor.Id, handle, header.Sequence, exception.Reason, tick);
        }

        switch (status)
        {
            case CommandDecodeStatus.Decoded:
                state.Movement.LastMoveSequence = header.Sequence;
                var moves = state.Movement.MoveScratch.Get<MoveCommand>();
                if (moves.Length == 1)
                {
                    var pending = new PendingMove(plan.Zone.Id, moves[0]);
                    if (state.Movement.PendingMoves.Count >= MaxPendingMoveInputs)
                    {
                        state.Movement.PendingMoves.Dequeue();
                    }

                    state.Movement.PendingMoves.Enqueue(pending);
                    state.Movement.MoveScratch.Clear();
                    _metrics?.Accepted();
                    return CommandOutcome.Accepted;
                }

                state.Movement.MoveScratch.Clear();
                _metrics?.Accepted();
                return CommandOutcome.Accepted;

            case CommandDecodeStatus.UnknownMessage:
            case CommandDecodeStatus.MalformedPayload:
            default:
                state.Movement.MoveScratch.Clear();
                _metrics?.DecodeFailed();
                return _ingress.Reject(
                    actor.Id,
                    handle,
                    header.Sequence,
                    CommandRejectionReason.InvalidMessage,
                    tick,
                    decoded: false
                );
        }
    }

    /// <summary>Appends at most one queued movement input to the zone boundary for this tick.</summary>
    /// <param name="actor">The session that owns the queue.</param>
    /// <param name="state">The session's ingress bookkeeping.</param>
    internal void EmitPendingMove(SessionActor actor, MovementState state)
    {
        while (state.PendingMoves.Count > 0)
        {
            var pending = state.PendingMoves.Dequeue();
            if (
                actor.State != SessionState.Active
                || actor.Observer.Zone != pending.Zone
                || !_zones.TryGet(pending.Zone, out var plan)
                || !plan.Zone.World.Entities.IsAlive(pending.Command.Actor)
            )
            {
                continue;
            }

            plan.Boundary.Commands.Add(pending.Command);
            return;
        }
    }
}
