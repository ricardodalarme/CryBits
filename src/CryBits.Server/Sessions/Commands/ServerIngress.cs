using System.Buffers;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Metrics;
using CryBits.Server.Options;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Game;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Sessions.Commands;

/// <summary>
/// What one ingress drain did.
/// </summary>
/// <param name="Tick">The tick the commands were drained for.</param>
/// <param name="Accepted">The commands appended to a zone command buffer.</param>
/// <param name="Rejected">The commands that produced a rejection fact.</param>
/// <param name="DecodeFailures">The frames that could not be decoded.</param>
/// <param name="Backlog">The commands still queued after the drain.</param>
/// <param name="ClosedSessions">The sessions ingress closed as invalid or overloaded.</param>
public readonly record struct IngressResult(
    Tick Tick,
    int Accepted,
    int Rejected,
    int DecodeFailures,
    int Backlog,
    int ClosedSessions
)
{
    /// <summary>The keyframe requests routed to the replication host.</summary>
    /// <remarks>
    /// A keyframe request is answered after the zones commit their tick, so it is counted separately from
    /// an accepted command: it changed nothing in the world and produced no typed command.
    /// </remarks>
    public int KeyframeRequests { get; init; }
}

/// <summary>
/// The ingress step of the ordered tick.
/// </summary>
/// <remarks>
/// The driver depends on this seam, not on <see cref="ServerIngress"/>, so the tick ordering can be tested
/// with a fake drain and the real ingress can be tested with a fake step.
/// </remarks>
public interface ICommandIngressStep
{
    /// <summary>Drains one bounded command batch per live session.</summary>
    /// <param name="tick">The tick the commands are applied in.</param>
    /// <returns>What the drain did.</returns>
    IngressResult Drain(Tick tick);
}

/// <summary>
/// Turns framed session commands into typed simulation commands at the tick boundary.
/// </summary>
/// <remarks>
/// <para>
/// This is the single reader of <see cref="ISessionCommandSource"/> (ADR-051). The queue is
/// process-global and ordered per session, so the drain enumerates sessions by ascending identity, takes
/// at most one bounded batch per session, and appends the typed commands to the zone buffer the session's
/// character lives in. The buffer order is therefore <c>(SessionId, Sequence)</c> by construction: sessions
/// ascend, and a session's frames ascend because a duplicate or regressed frame is rejected instead of
/// appended.
/// </para>
/// <para>
/// A transport callback never reaches this type: the session actor copies the frame into the queue, and the
/// tick calls <see cref="Drain"/>. Nothing here mutates the world, the database, or the content catalog;
/// the only mutation is appending a command to a buffer that systems consume later in the same tick.
/// </para>
/// <para>
/// Every refusal is a <see cref="CommandRejectedEvent"/> with a stable reason. A tick is never aborted by a
/// client command. A session that is not in a state to command, or that saturates its batch for several
/// consecutive ticks, is closed through the actor's public abort request, not by reaching into session
/// internals.
/// </para>
/// </remarks>
public sealed class ServerIngress : ICommandIngressStep
{
    private const int ChannelCount = 4;
    private const int MaxPendingMoveInputs = 8;

    private readonly ISessionCommandSource _source;
    private readonly ISessionManager _sessions;
    private readonly IZoneTickSource _zones;
    private readonly ICommandMessageDecoder _decoder;
    private readonly ICommandRejectionSink _rejections;
    private readonly IKeyframeRequestSink _keyframes;
    private readonly IProtocolErrorSink _protocolErrors;
    private readonly ServerIngressOptions _options;
    private readonly int _hertz;
    private readonly IngressMetrics? _metrics;
    private readonly ILogger<ServerIngress> _logger;
    private readonly Dictionary<SessionId, SessionIngressState> _states = [];
    private readonly ZoneActorIndex _actors = new();
    private readonly List<SessionId> _pruneScratch = [];

    private SessionActor[] _sessionScratch = new SessionActor[16];

    /// <summary>Creates ingress.</summary>
    /// <param name="source">The ordered command queue the actors write to.</param>
    /// <param name="sessions">The live session registry.</param>
    /// <param name="zones">The simulated zones and their command buffers.</param>
    /// <param name="decoder">The typed command decoder.</param>
    /// <param name="rejections">The rejection sink.</param>
    /// <param name="rate">The fixed tick rate, used to refill the per-session command budget.</param>
    /// <param name="options">The bounds, or <see langword="null"/> for the defaults.</param>
    /// <param name="metrics">The metrics recorder, or <see langword="null"/> when none is configured.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="keyframes">
    /// The keyframe-request sink, or <see langword="null"/> for
    /// <see cref="DiscardingKeyframeRequestSink"/>. A keyframe request is not a gameplay command, so it is
    /// routed here instead of being rejected as an unknown message.
    /// </param>
    /// <param name="protocolErrors">
    /// The framed protocol-error sink, or <see langword="null"/> for
    /// <see cref="DiscardingProtocolErrorSink"/>. It answers a rejection that names no acting entity, so a
    /// client learns why a frame it sent was refused instead of waiting for a reply that never comes.
    /// </param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The options are out of range.</exception>
    public ServerIngress(
        ISessionCommandSource source,
        ISessionManager sessions,
        IZoneTickSource zones,
        ICommandMessageDecoder decoder,
        ICommandRejectionSink rejections,
        TickRate rate,
        ServerIngressOptions? options = null,
        IngressMetrics? metrics = null,
        ILogger<ServerIngress>? logger = null,
        IKeyframeRequestSink? keyframes = null,
        IProtocolErrorSink? protocolErrors = null
    )
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _zones = zones ?? throw new ArgumentNullException(nameof(zones));
        _decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
        _rejections = rejections ?? throw new ArgumentNullException(nameof(rejections));
        _keyframes = keyframes ?? DiscardingKeyframeRequestSink.Instance;
        _protocolErrors = protocolErrors ?? DiscardingProtocolErrorSink.Instance;

        if (rate.Hertz < TickRate.MinHertz)
        {
            throw new ArgumentOutOfRangeException(
                nameof(rate),
                rate,
                "The tick rate is not initialized; construct it with a positive hertz value."
            );
        }

        _hertz = rate.Hertz;
        _options = options ?? new ServerIngressOptions();
        _options.Validate();
        _metrics = metrics;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ServerIngress>.Instance;
    }

    /// <summary>The commands still queued after the last drain.</summary>
    public int Backlog => _source.Count;

    /// <summary>The number of zone indexes built during the last drain.</summary>
    /// <remarks>
    /// At most one per zone that had a live session in the tick. It is diagnostic data: a value that grows
    /// with the session count instead of the zone count means the per-zone cache regressed.
    /// </remarks>
    public int ZoneIndexBuilds => _actors.BuildsThisTick;

    /// <inheritdoc />
    /// <remarks>
    /// The method is deterministic for a given queue state: sessions are visited in ascending identity
    /// order and a session's own commands are visited in arrival order, which is its frame sequence order.
    /// </remarks>
    public IngressResult Drain(Tick tick)
    {
        PurgeVanishedSessions();
        _actors.BeginTick();

        var count = SnapshotSessions();
        var accepted = 0;
        var rejected = 0;
        var decodeFailures = 0;
        var keyframeRequests = 0;
        var closed = 0;

        for (var index = 0; index < count; index++)
        {
            var actor = _sessionScratch[index];
            var state = GetState(actor.Id);
            state.Refill(_options, _hertz);

            var saturated = true;

            for (var commandIndex = 0; commandIndex < _options.MaxCommandsPerSessionPerTick; commandIndex++)
            {
                if (!_source.TryDequeue(actor.Id, out var command))
                {
                    saturated = false;
                    break;
                }

                var outcome = Process(in command, actor, tick, state);

                switch (outcome)
                {
                    case CommandOutcome.Accepted:
                        accepted++;
                        break;

                    case CommandOutcome.Rejected:
                        rejected++;
                        break;

                    case CommandOutcome.DecodeFailed:
                        rejected++;
                        decodeFailures++;
                        break;

                    case CommandOutcome.KeyframeRequested:
                        keyframeRequests++;
                        break;

                    case CommandOutcome.SessionInvalid:
                        closed++;
                        saturated = false;
                        break;

                    default:
                        break;
                }

                if (outcome == CommandOutcome.SessionInvalid)
                {
                    break;
                }
            }

            EmitPendingMove(actor, state);

            if (saturated)
            {
                state.SaturatedTicks++;

                if (state.SaturatedTicks >= _options.MaxSaturatedTicks)
                {
                    CloseSession(actor, SessionCloseReason.InternalError, "its command batch stayed saturated");
                    closed++;
                }
            }
            else
            {
                state.SaturatedTicks = 0;
            }
        }

        var backlog = _source.Count;
        _metrics?.RecordBacklog(backlog);

        return new IngressResult(tick, accepted, rejected, decodeFailures, backlog, closed)
        {
            KeyframeRequests = keyframeRequests,
        };
    }

    /// <summary>Processes one queued command.</summary>
    private CommandOutcome Process(in SessionCommand command, SessionActor actor, Tick tick, SessionIngressState state)
    {
        if (command.Payload.Length > _options.MaxPayloadBytes)
        {
            return Reject(
                actor.Id,
                EntityHandle.None,
                command.Sequence,
                CommandRejectionReason.OutOfRange,
                tick,
                protocolCode: ProtocolErrorCode.BadFrame
            );
        }

        if (command.Channel == ChannelKind.Movement)
        {
            return ProcessMovementBundle(in command, actor, state, tick);
        }

        var frame = FrameCodec.Read(new ReadOnlySequence<byte>(command.Payload));
        if (!frame.Success)
        {
            _metrics?.DecodeFailed();
            _logger.LogDebug(
                "Session {SessionId} sent a frame that failed to decode with {FrameError}; the command is rejected without closing the session.",
                actor.Id,
                frame.Error?.Code ?? FrameErrorCode.None
            );

            return Reject(
                actor.Id,
                EntityHandle.None,
                command.Sequence,
                CommandRejectionReason.InvalidMessage,
                tick,
                decoded: false,
                protocolCode: ProtocolErrorCode.BadFrame
            );
        }

        var header = frame.Header;

        // A keyframe request is a control fact about the client's replica, not a gameplay command. It is
        // routed to replication before the command-channel checks, because the schema declares it on the
        // control channel and the command decoder would reject it as an unknown message.
        if (header.MessageId == MessageIds.KeyframeRequest)
        {
            return RouteKeyframeRequest(command, header, frame.Payload, actor, state, tick);
        }

        if (header.MessageId == MessageIds.Move)
        {
            return ProcessMove(in command, in header, frame.Payload, actor, state, tick);
        }

        if (command.Channel != ChannelKind.Commands || header.Channel != MessageChannel.Commands)
        {
            return Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.Unauthorized,
                tick,
                protocolCode: ProtocolErrorCode.BadFrame
            );
        }

        // The frame channel is only a transport hint. The schema is the authority on which message a
        // peer may send, so a declared control/bulk/snapshot message carried on the command stream is a
        // protocol misuse, not a game command: reject it before the typed decoder ever sees it.
        if (
            _options.RequireDeclaredCommandChannel
            && MessageChannels.Of(header.MessageId) is not MessageChannel.Commands
        )
        {
            return Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.InvalidMessage,
                tick,
                protocolCode: ProtocolErrorCode.UnknownMessage
            );
        }

        // Rate limiting is deliberately silent: the client is already over its budget, and answering every
        // over-budget frame would multiply the traffic the budget bounds. The metric still counts it.
        if (!state.TryConsumeToken())
        {
            return Reject(actor.Id, EntityHandle.None, header.Sequence, CommandRejectionReason.RateLimited, tick);
        }

        if (header.Sequence == 0 || !state.TryAdvanceSequence((int)header.Channel, header.Sequence))
        {
            return Reject(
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
            CloseSession(actor, SessionCloseReason.NotReady, "it sent a command outside the Active state");
            return CommandOutcome.SessionInvalid;
        }

        if (actor.Observer.Zone.IsEmpty || !_zones.TryGet(actor.Observer.Zone, out var plan))
        {
            CloseSession(actor, SessionCloseReason.InternalError, "its observed zone is not simulated");
            return CommandOutcome.SessionInvalid;
        }

        if (
            !_actors.TryResolve(plan.Zone, tick, actor.Character.Key, out var handle)
            || !plan.Zone.World.Entities.IsAlive(handle)
        )
        {
            return Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.InvalidState,
                tick,
                protocolCode: ProtocolErrorCode.InvalidState
            );
        }

        var decoded = new CommandFrame(
            actor.Id,
            plan.Zone.Id,
            handle,
            header.Sequence,
            header.Channel,
            header.MessageId,
            frame.Payload.IsEmpty ? ReadOnlyMemory<byte>.Empty
                : frame.Payload.IsSingleSegment ? frame.Payload.First
                : frame.Payload.ToArray()
        );

        var policy = _decoder.PolicyOf(in decoded);
        if (
            policy.RefusedWhileDead
            && plan.Zone.World.Has<VitalPools>(handle)
            && plan.Zone.World.Read<VitalPools>(handle).IsDead
        )
        {
            return Reject(actor.Id, handle, header.Sequence, CommandRejectionReason.InvalidState, tick);
        }

        if (policy.PerSecond > 0 && !state.TryCount(policy, tick.Value / _hertz))
        {
            return Reject(actor.Id, handle, header.Sequence, CommandRejectionReason.RateLimited, tick);
        }

        CommandDecodeStatus status;

        try
        {
            status = _decoder.Decode(in decoded, plan.Boundary.Commands);
        }
        catch (CommandValidationException exception)
        {
            // A move that cannot name the session's actor is a repeated input sent from the zone the
            // character just left; the client cannot act on a refusal for a held direction, so drop it.
            // Other commands are dropped without an answer only until the client acknowledges a snapshot
            // of this zone, while they can still name the aliases of the zone it left.
            if (
                exception.Reason is CommandRejectionReason.Unauthorized or CommandRejectionReason.UnknownTarget
                && (header.MessageId == MessageIds.Move || !actor.Observer.HasAckedSnapshot)
            )
            {
                _metrics?.Rejected(exception.Reason);
                return CommandOutcome.Rejected;
            }

            return Reject(actor.Id, handle, header.Sequence, exception.Reason, tick);
        }

        switch (status)
        {
            case CommandDecodeStatus.Decoded:
                _metrics?.Accepted();
                return CommandOutcome.Accepted;

            case CommandDecodeStatus.UnknownMessage:
                _metrics?.DecodeFailed();
                return Reject(
                    actor.Id,
                    handle,
                    header.Sequence,
                    CommandRejectionReason.InvalidMessage,
                    tick,
                    decoded: false
                );

            case CommandDecodeStatus.MalformedPayload:
                _metrics?.DecodeFailed();
                return Reject(
                    actor.Id,
                    handle,
                    header.Sequence,
                    CommandRejectionReason.InvalidMessage,
                    tick,
                    decoded: false
                );

            default:
                _metrics?.DecodeFailed();
                return Reject(
                    actor.Id,
                    handle,
                    header.Sequence,
                    CommandRejectionReason.InvalidMessage,
                    tick,
                    decoded: false
                );
        }
    }

    /// <summary>The most movement inputs one message may repeat.</summary>
    private const int MaxMovementFrames = 4;

    /// <summary>Parses one unreliable movement bundle and queues each fresh input.</summary>
    /// <param name="command">The queued movement payload.</param>
    /// <param name="actor">The session that sent the bundle.</param>
    /// <param name="state">The session's ingress bookkeeping.</param>
    /// <param name="tick">The tick being drained.</param>
    /// <returns>Whether any fresh input was queued.</returns>
    private CommandOutcome ProcessMovementBundle(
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
                return Reject(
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
                return Reject(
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
                return Reject(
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
    private CommandOutcome ProcessMove(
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
            return Reject(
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
            return Reject(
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
            CloseSession(actor, SessionCloseReason.NotReady, "it sent a command outside the Active state");
            return CommandOutcome.SessionInvalid;
        }

        if (actor.Observer.Zone.IsEmpty || !_zones.TryGet(actor.Observer.Zone, out var plan))
        {
            CloseSession(actor, SessionCloseReason.InternalError, "its observed zone is not simulated");
            return CommandOutcome.SessionInvalid;
        }

        if (
            !_actors.TryResolve(plan.Zone, tick, actor.Character.Key, out var handle)
            || !plan.Zone.World.Entities.IsAlive(handle)
        )
        {
            return Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.InvalidState,
                tick,
                protocolCode: ProtocolErrorCode.InvalidState
            );
        }

        if (state.MoveZone != plan.Zone.Id)
        {
            state.MoveZone = plan.Zone.Id;
            state.LastMoveSequence = 0;
            state.PendingMoves.Clear();
        }

        if (state.LastMoveSequence != 0 && unchecked((int)(header.Sequence - state.LastMoveSequence)) <= 0)
        {
            return CommandOutcome.Ignored;
        }

        if (!state.TryConsumeToken())
        {
            return Reject(actor.Id, EntityHandle.None, header.Sequence, CommandRejectionReason.RateLimited, tick);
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

        state.MoveScratch.Clear();
        CommandDecodeStatus status;
        try
        {
            status = _decoder.Decode(in decoded, state.MoveScratch);
        }
        catch (CommandValidationException exception)
        {
            state.MoveScratch.Clear();
            if (exception.Reason is CommandRejectionReason.Unauthorized or CommandRejectionReason.UnknownTarget)
            {
                state.LastMoveSequence = header.Sequence;
                _metrics?.Rejected(exception.Reason);
                return CommandOutcome.Ignored;
            }

            return Reject(actor.Id, handle, header.Sequence, exception.Reason, tick);
        }

        switch (status)
        {
            case CommandDecodeStatus.Decoded:
                state.LastMoveSequence = header.Sequence;
                var moves = state.MoveScratch.Get<MoveCommand>();
                if (moves.Length == 1)
                {
                    var pending = new PendingMove(plan.Zone.Id, moves[0]);
                    if (state.PendingMoves.Count >= MaxPendingMoveInputs)
                    {
                        state.PendingMoves.Dequeue();
                    }

                    state.PendingMoves.Enqueue(pending);
                    state.MoveScratch.Clear();
                    _metrics?.Accepted();
                    return CommandOutcome.Accepted;
                }

                state.MoveScratch.Clear();
                _metrics?.Accepted();
                return CommandOutcome.Accepted;

            case CommandDecodeStatus.UnknownMessage:
            case CommandDecodeStatus.MalformedPayload:
            default:
                state.MoveScratch.Clear();
                _metrics?.DecodeFailed();
                return Reject(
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
    private void EmitPendingMove(SessionActor actor, SessionIngressState state)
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

    /// <summary>Routes one keyframe request to the replication host.</summary>
    /// <param name="command">The queued session command the frame arrived in.</param>
    /// <param name="header">The decoded frame header.</param>
    /// <param name="payload">The frame payload, without the header.</param>
    /// <param name="actor">The session that sent the request.</param>
    /// <param name="state">The session's ingress bookkeeping.</param>
    /// <param name="tick">The tick being drained.</param>
    /// <returns>What the request produced.</returns>
    /// <remarks>
    /// A keyframe request shares the session's control sequence lane and its command budget, because it is
    /// client-driven work like a command but far more expensive. It is only a request: the host answers it
    /// after the zones commit the tick, and a request that names a zone the session already left is
    /// dropped there instead of becoming a protocol error.
    /// </remarks>
    private CommandOutcome RouteKeyframeRequest(
        in SessionCommand command,
        FrameHeader header,
        ReadOnlySequence<byte> payload,
        SessionActor actor,
        SessionIngressState state,
        Tick tick
    )
    {
        if (command.Channel != ChannelKind.Control || header.Channel != MessageChannel.Control)
        {
            return Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.Unauthorized,
                tick,
                protocolCode: ProtocolErrorCode.BadFrame
            );
        }

        if (!state.TryConsumeToken())
        {
            return Reject(actor.Id, EntityHandle.None, header.Sequence, CommandRejectionReason.RateLimited, tick);
        }

        if (header.Sequence == 0 || !state.TryAdvanceSequence((int)header.Channel, header.Sequence))
        {
            return Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.InvalidSequence,
                tick,
                protocolCode: ProtocolErrorCode.InvalidState
            );
        }

        if (actor.State != SessionState.Active || actor.Character is null || actor.Observer.Zone.IsEmpty)
        {
            return Reject(
                actor.Id,
                EntityHandle.None,
                header.Sequence,
                CommandRejectionReason.InvalidState,
                tick,
                protocolCode: ProtocolErrorCode.InvalidState
            );
        }

        // The sink keeps the payload until the zone commits its tick, so the copy must not alias the
        // transport buffer.
        _keyframes.Request(actor.Id, payload.ToArray());
        return CommandOutcome.KeyframeRequested;
    }

    /// <summary>Emits one rejection fact and records it.</summary>
    /// <param name="sessionId">The session that sent the rejected frame.</param>
    /// <param name="actor">The acting handle, or <see cref="EntityHandle.None"/> for a protocol rejection.</param>
    /// <param name="sequence">The frame sequence the rejection names.</param>
    /// <param name="reason">The stable game-level reason.</param>
    /// <param name="tick">The tick being drained.</param>
    /// <param name="decoded">Whether the frame decoded; a decode failure is counted separately.</param>
    /// <param name="protocolCode">
    /// The framed protocol error to send, or <see cref="ProtocolErrorCode.None"/> to stay silent. Only a
    /// rejection with no acting entity has a protocol code: a game rejection with a live actor travels as a
    /// typed event instead, and rate limiting is deliberately silent.
    /// </param>
    /// <returns>What the rejection produced.</returns>
    private CommandOutcome Reject(
        SessionId sessionId,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason,
        Tick tick,
        bool decoded = true,
        ProtocolErrorCode protocolCode = ProtocolErrorCode.None
    )
    {
        _metrics?.Rejected(reason);

        if (actor.IsNone && protocolCode != ProtocolErrorCode.None)
        {
            // The rejection names no actor, so it cannot be addressed by alias. A framed error is the only
            // way the client learns that this frame will never be applied.
            _protocolErrors.Reject(sessionId, protocolCode, DetailFor(reason));
        }

        var rejection = new CommandRejectedEvent(actor, sequence, reason, tick);
        _rejections.Reject(in rejection);

        _logger.LogDebug(
            "Session {SessionId} command {Sequence} was rejected with {Reason}.",
            sessionId,
            sequence,
            reason
        );

        return decoded ? CommandOutcome.Rejected : CommandOutcome.DecodeFailed;
    }

    /// <summary>Returns the deterministic, non-sensitive detail of one protocol rejection.</summary>
    /// <param name="reason">The stable game-level reason.</param>
    /// <returns>A fixed sentence; no peer-supplied text is ever echoed.</returns>
    private static string DetailFor(CommandRejectionReason reason) =>
        reason switch
        {
            CommandRejectionReason.InvalidMessage => "The frame is not an accepted command payload.",
            CommandRejectionReason.InvalidSequence => "The frame sequence is zero, repeated, or regressed.",
            CommandRejectionReason.InvalidState => "The session or its character cannot accept a command yet.",
            CommandRejectionReason.Unauthorized => "The frame named a channel or entity this session may not use.",
            CommandRejectionReason.OutOfRange => "The frame or a field exceeds the accepted bound.",
            _ => "The frame was rejected.",
        };

    /// <summary>Closes a session through the actor's public abort request.</summary>
    private void CloseSession(SessionActor actor, SessionCloseReason reason, string detail)
    {
        if (actor.IsLeaving)
        {
            Purge(actor.Id);
            return;
        }

        _logger.LogWarning("Session {SessionId} is being closed because {Detail}.", actor.Id, detail);
        _metrics?.SessionClosed();
        actor.RequestAbort(reason);
        Purge(actor.Id);
    }

    /// <summary>Drops every queued command of a session that can no longer apply them.</summary>
    private void Purge(SessionId sessionId)
    {
        var dropped = _source.Remove(sessionId);

        if (dropped > 0)
        {
            _logger.LogDebug(
                "Dropped {Dropped} command(s) of session {SessionId} because it is no longer live.",
                dropped,
                sessionId
            );
        }

        _states.Remove(sessionId);
    }

    /// <summary>Forgets sessions that disconnected without ingress closing them.</summary>
    /// <remarks>
    /// A session can vanish between drains: the actor is aborted, or the transport closes, before ingress
    /// ever dequeued its commands. The queue's own session set is the authority here, because a session
    /// that was never drained has no ingress state entry to prune; enumerating only the live sessions
    /// would leave those commands queued for the process lifetime.
    /// </remarks>
    private void PurgeVanishedSessions()
    {
        foreach (var sessionId in _source.QueuedSessions)
        {
            if (!_sessions.TryGet(sessionId, out _))
            {
                Purge(sessionId);
            }
        }

        _pruneScratch.Clear();

        foreach (var pair in _states)
        {
            if (!_sessions.TryGet(pair.Key, out _))
            {
                _pruneScratch.Add(pair.Key);
            }
        }

        for (var index = 0; index < _pruneScratch.Count; index++)
        {
            _states.Remove(_pruneScratch[index]);
        }
    }

    /// <summary>Copies the live sessions into the reusable scratch array and sorts by identity.</summary>
    /// <returns>The number of sessions copied.</returns>
    private int SnapshotSessions()
    {
        var live = _sessions.Sessions;

        if (_sessionScratch.Length < live.Count)
        {
            _sessionScratch = new SessionActor[Math.Max(live.Count, _sessionScratch.Length * 2)];
        }

        var count = 0;
        foreach (var actor in live)
        {
            _sessionScratch[count++] = actor;
        }

        Array.Sort(_sessionScratch, 0, count, SessionOrder.Instance);
        return count;
    }

    /// <summary>Gets or creates the per-session ingress bookkeeping.</summary>
    private SessionIngressState GetState(SessionId sessionId)
    {
        if (!_states.TryGetValue(sessionId, out var state))
        {
            state = new SessionIngressState();
            _states.Add(sessionId, state);
        }

        return state;
    }

    /// <summary>Orders sessions by ascending identity so the drain order never depends on a dictionary.</summary>
    private sealed class SessionOrder : IComparer<SessionActor>
    {
        /// <summary>The shared comparer.</summary>
        public static SessionOrder Instance { get; } = new();

        /// <inheritdoc />
        public int Compare(SessionActor? x, SessionActor? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            return x.Id.Value.CompareTo(y.Id.Value);
        }
    }

    /// <summary>The per-session sequence, budget, and saturation state.</summary>
    private sealed class SessionIngressState
    {
        private readonly Dictionary<ushort, (long Second, int Count)> _sent = [];

        public bool TryCount(CommandPolicy policy, long second)
        {
            var (last, count) = _sent.GetValueOrDefault(policy.Command);
            count = last == second ? count : 0;
            if (count >= policy.PerSecond)
            {
                return false;
            }

            _sent[policy.Command] = (second, count + 1);
            return true;
        }

        private readonly uint[] _lastSequence = new uint[ChannelCount];

        public Queue<PendingMove> PendingMoves { get; } = new();

        public CommandBuffer MoveScratch { get; } = new();

        public uint LastMoveSequence { get; set; }

        public ZoneId MoveZone { get; set; }

        public int Tokens { get; private set; }

        public int Remainder { get; private set; }

        public int SaturatedTicks { get; set; }

        /// <summary>Refills the token bucket for one tick.</summary>
        public void Refill(ServerIngressOptions options, int hertz)
        {
            var tokens = options.CommandsPerSecond / hertz;
            Remainder += options.CommandsPerSecond % hertz;

            if (Remainder >= hertz)
            {
                Remainder -= hertz;
                tokens++;
            }

            Tokens = Math.Min(options.BurstCapacity, Tokens + tokens);
        }

        /// <summary>Spends one token, or reports that the session is over its budget.</summary>
        public bool TryConsumeToken()
        {
            if (Tokens <= 0)
            {
                return false;
            }

            Tokens--;
            return true;
        }

        /// <summary>Advances the per-channel sequence, rejecting a zero, duplicate, or regressed frame.</summary>
        public bool TryAdvanceSequence(int channelIndex, uint sequence)
        {
            if (sequence == 0 || (uint)channelIndex >= (uint)_lastSequence.Length)
            {
                return false;
            }

            if (sequence <= _lastSequence[channelIndex])
            {
                return false;
            }

            _lastSequence[channelIndex] = sequence;
            return true;
        }
    }

    /// <summary>What one command produced.</summary>
    private enum CommandOutcome
    {
        /// <summary>The typed command was appended.</summary>
        Accepted = 0,

        /// <summary>The command was rejected and the session kept its state.</summary>
        Rejected = 1,

        /// <summary>The frame could not be decoded and the command was rejected.</summary>
        DecodeFailed = 2,

        /// <summary>The session was closed because it could not command.</summary>
        SessionInvalid = 3,

        /// <summary>A keyframe request was routed to the replication host.</summary>
        KeyframeRequested = 4,

        /// <summary>A duplicate or stale movement input was ignored without a rejection.</summary>
        Ignored = 5,
    }

    /// <summary>One validated movement input waiting for a tick boundary slot.</summary>
    /// <param name="Zone">The zone the input belongs to.</param>
    /// <param name="Command">The typed movement command.</param>
    private readonly record struct PendingMove(ZoneId Zone, MoveCommand Command);
}
