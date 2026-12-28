using System.Buffers;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Metrics;
using CryBits.Server.Options;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Sessions;

/// <summary>
/// The administrative commands of one session: their frame budget, sequence guard and results.
/// </summary>
internal sealed class SessionAdminChannel
{
    private readonly IServerClock _clock;
    private readonly ISessionFrames _frames;
    private readonly ILogger<SessionActor> _logger;
    private readonly ServerMetrics? _metrics;
    private readonly IStaffCommands? _staffCommands;
    private readonly ServerIngressOptions _adminIngressOptions;
    private int _adminTokens;
    private long _adminRefillRemainder;
    private long _adminRefillStamp;
    private uint _adminLastSequence;

    public SessionAdminChannel(
        SessionId id,
        IServerClock clock,
        ISessionFrames frames,
        ILogger<SessionActor> logger,
        ServerMetrics? metrics,
        IStaffCommands? staffCommands,
        ServerIngressOptions ingressOptions
    )
    {
        Id = id;
        _clock = clock;
        _frames = frames;
        _logger = logger;
        _metrics = metrics;
        _staffCommands = staffCommands;
        _adminIngressOptions = ingressOptions;
        _adminIngressOptions.Validate();
        _adminTokens = _adminIngressOptions.BurstCapacity;
        _adminRefillStamp = clock.NowMilliseconds;
    }

    private SessionId Id { get; }

    /// <summary>Handles one admin frame of an active session.</summary>
    /// <returns><see langword="false"/> when the payload is not an admin command.</returns>
    public async ValueTask<bool> TryHandleAsync(
        ReadOnlyMemory<byte> payload,
        Guid accountId,
        byte accessLevel,
        Action touch,
        CancellationToken cancellationToken
    )
    {
        if (!TryReadAdminCommand(payload, out var request, out var sequence))
        {
            return false;
        }

        touch();
        switch (AdmitAdminFrame(sequence))
        {
            case AdminFrameAdmission.Admitted:
                await HandleAdminCommandAsync(request, accountId, accessLevel, cancellationToken).ConfigureAwait(false);
                break;
            case AdminFrameAdmission.InvalidSequence:
                await SendAdminFrameSequenceErrorAsync(cancellationToken).ConfigureAwait(false);
                break;
            default:
                break;
        }

        return true;
    }

    private static bool TryReadAdminCommand(
        ReadOnlyMemory<byte> payload,
        out AdminCommandRequest request,
        out uint sequence
    )
    {
        request = default;
        sequence = 0;
        FrameReadResult frame;
        try
        {
            frame = FrameCodec.Read(new ReadOnlySequence<byte>(payload));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }

        if (
            !frame.Success
            || frame.Header.MessageId != MessageIds.AdminCommandRequest
            || frame.Header.Channel != MessageChannel.Control
        )
        {
            return false;
        }

        var body = frame.Payload.IsSingleSegment ? frame.Payload.FirstSpan.ToArray() : frame.Payload.ToArray();
        if (
            !MessageRegistry.TryRead(MessageIds.AdminCommandRequest, body, out var decoded)
            || decoded is not AdminCommandRequest typed
        )
        {
            return false;
        }

        request = typed;
        sequence = frame.Header.Sequence;
        return true;
    }

    /// <summary>Refills the administrative frame budget from elapsed server time.</summary>
    private void RefillAdminBudget()
    {
        var now = _clock.NowMilliseconds;
        if (now <= _adminRefillStamp)
        {
            return;
        }

        var elapsed = Math.Min(now - _adminRefillStamp, 60_000);
        _adminRefillStamp = now;
        var numerator = (elapsed * _adminIngressOptions.CommandsPerSecond) + _adminRefillRemainder;
        var added = numerator / 1000;
        _adminRefillRemainder = numerator % 1000;
        if (added > 0)
        {
            _adminTokens = (int)
                Math.Min(_adminIngressOptions.BurstCapacity, _adminTokens + Math.Min(added, int.MaxValue));
        }
    }

    private AdminFrameAdmission AdmitAdminFrame(uint sequence)
    {
        RefillAdminBudget();
        if (_adminTokens <= 0)
        {
            _metrics?.CommandsRejected(1);
            _logger.LogDebug("Session {SessionId} admin frame was rate limited.", Id);
            return AdminFrameAdmission.RateLimited;
        }

        _adminTokens--;
        if (sequence == 0 || sequence <= _adminLastSequence)
        {
            _metrics?.CommandsRejected(1);
            _logger.LogDebug(
                "Session {SessionId} admin frame sequence {Sequence} is zero, repeated, or regressed.",
                Id,
                sequence
            );
            return AdminFrameAdmission.InvalidSequence;
        }

        _adminLastSequence = sequence;
        _metrics?.CommandsAccepted(1);
        return AdminFrameAdmission.Admitted;
    }

    private async ValueTask SendAdminFrameSequenceErrorAsync(CancellationToken cancellationToken)
    {
        _metrics?.ProtocolError((ushort)ProtocolErrorCode.InvalidState);
        try
        {
            await _frames
                .SendProtocolErrorAsync(
                    ProtocolErrorCode.InvalidState,
                    "The frame sequence is zero, repeated, or regressed.",
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(exception, "Sending the admin frame sequence error for session {SessionId} failed.", Id);
        }
    }

    private enum AdminFrameAdmission
    {
        Admitted = 0,
        RateLimited = 1,
        InvalidSequence = 2,
    }

    private async ValueTask HandleAdminCommandAsync(
        AdminCommandRequest request,
        Guid accountId,
        byte accessLevel,
        CancellationToken cancellationToken
    )
    {
        if (_staffCommands is null)
        {
            await SendAdminResultAsync(4, "Administration is not available on this server.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var requestedBy =
            accountId == Guid.Empty
                ? "session:" + Id.Value.ToString("D", System.Globalization.CultureInfo.InvariantCulture)
                : "account:" + accountId.ToString("D", System.Globalization.CultureInfo.InvariantCulture);
        var reply = await _staffCommands
            .ExecuteAsync(request, requestedBy, accountId, accessLevel, cancellationToken)
            .ConfigureAwait(false);
        if (reply.ErrorCode == 0 && request.Action == AdminActionKind.Reports)
        {
            if (reply.Page is not { } page)
            {
                _logger.LogError(
                    "The staff report page of session {SessionId} could not be read from the command result.",
                    Id
                );
                await SendAdminResultAsync(
                        StaffReply.PersistenceFailed,
                        "The staff report page could not be prepared.",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return;
            }

            // Encode the page before answering success: a page that cannot be encoded is a failed
            // request, never a success followed by a silently dropped frame.
            if (!TryEncodeMessage(MessageIds.AdminReportsPage, page, out var pagePayload))
            {
                await SendAdminResultAsync(
                        StaffReply.PersistenceFailed,
                        "The staff report page could not be encoded.",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return;
            }

            await SendAdminResultAsync(0, reply.Message, cancellationToken).ConfigureAwait(false);
            await SendEncodedAsync(MessageIds.AdminReportsPage, pagePayload, cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendAdminResultAsync(reply.ErrorCode, reply.Message, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask SendAdminResultAsync(ushort errorCode, string message, CancellationToken cancellationToken)
    {
        if (
            !TryEncodeMessage(
                MessageIds.AdminCommandResult,
                new AdminCommandResult(errorCode, message),
                out var payload
            )
        )
        {
            return;
        }

        await SendEncodedAsync(MessageIds.AdminCommandResult, payload, cancellationToken).ConfigureAwait(false);
    }

    private bool TryEncodeMessage(ushort messageId, object message, out byte[] payload)
    {
        payload = [];
        try
        {
            var writer = new ArrayBufferWriter<byte>(256);
            if (!MessageRegistry.TryWrite(messageId, message, writer))
            {
                _logger.LogError(
                    "Encoding message {MessageId} for session {SessionId} was refused: the payload violates its wire bounds.",
                    messageId,
                    Id
                );
                return false;
            }

            payload = writer.WrittenSpan.ToArray();
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(exception, "Encoding message {MessageId} for session {SessionId} failed.", messageId, Id);
            return false;
        }
    }

    private async ValueTask SendEncodedAsync(ushort messageId, byte[] payload, CancellationToken cancellationToken)
    {
        try
        {
            await _frames
                .SendAsync(messageId, MessageChannel.Control, payload, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Sending message {MessageId} for session {SessionId} failed.", messageId, Id);
        }
    }
}
