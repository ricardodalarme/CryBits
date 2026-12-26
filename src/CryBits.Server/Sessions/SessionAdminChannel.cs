using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Admin;
using CryBits.Server.Characters;
using CryBits.Server.Ingress;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Buffers;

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
    private readonly IAdminService? _adminCommands;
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
        IAdminService? adminCommands,
        ServerIngressOptions ingressOptions)
    {
        Id = id;
        _clock = clock;
        _frames = frames;
        _logger = logger;
        _metrics = metrics;
        _adminCommands = adminCommands;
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
        CancellationToken cancellationToken)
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
        out uint sequence)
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

        if (!frame.Success
            || frame.Header.MessageId != MessageIds.AdminCommandRequest
            || frame.Header.Channel != MessageChannel.Control)
        {
            return false;
        }

        byte[] body = frame.Payload.IsSingleSegment
            ? frame.Payload.FirstSpan.ToArray()
            : frame.Payload.ToArray();
        if (!MessageRegistry.TryRead(MessageIds.AdminCommandRequest, body, out object? decoded)
            || decoded is not AdminCommandRequest typed)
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
            _adminTokens = (int)Math.Min(
                _adminIngressOptions.BurstCapacity,
                _adminTokens + Math.Min(added, int.MaxValue));
        }
    }

    private AdminFrameAdmission AdmitAdminFrame(uint sequence)
    {
        RefillAdminBudget();
        if (_adminTokens <= 0)
        {
            _metrics?.CommandsRejected(1);
            _logger.LogDebug(
                "Session {SessionId} admin frame was rate limited.",
                Id);
            return AdminFrameAdmission.RateLimited;
        }

        _adminTokens--;
        if (sequence == 0 || sequence <= _adminLastSequence)
        {
            _metrics?.CommandsRejected(1);
            _logger.LogDebug(
                "Session {SessionId} admin frame sequence {Sequence} is zero, repeated, or regressed.",
                Id,
                sequence);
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
            await _frames.SendProtocolErrorAsync(
                    ProtocolErrorCode.InvalidState,
                    "The frame sequence is zero, repeated, or regressed.",
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(
                exception,
                "Sending the admin frame sequence error for session {SessionId} failed.",
                Id);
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
        CancellationToken cancellationToken)
    {
        if (_adminCommands is null)
        {
            await SendAdminResultAsync(
                    4,
                    "Administration is not available on this server.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var requestedBy = accountId == Guid.Empty
    ? "session:" + Id.Value.ToString("D", System.Globalization.CultureInfo.InvariantCulture)
    : "account:" + accountId.ToString("D", System.Globalization.CultureInfo.InvariantCulture);
        var command = BuildAdminCommand(request, requestedBy, accountId, accessLevel);
        var result = await _adminCommands.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            await SendAdminResultAsync(0, result.Value.Message, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await SendAdminResultAsync(
                    AdminWireErrors.CodeFor(result.Error.Code),
                    result.Error.Message,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static AdminCommand BuildAdminCommand(
        AdminCommandRequest request,
        string requestedBy,
        Guid accountId,
        byte accessLevel)
    {
        var arguments = request.Action switch
        {
            AdminActionKind.Kick or AdminActionKind.Ban =>
                string.IsNullOrEmpty(request.Text)
                    ? new[] { request.Target }
                    : new[] { request.Target, request.Text },
            AdminActionKind.Unban or AdminActionKind.Mute or AdminActionKind.Unmute =>
                new[] { request.Target },
            AdminActionKind.Teleport =>
                new[]
                {
                    request.Target,
                    request.Map.ToString("D", System.Globalization.CultureInfo.InvariantCulture),
                    request.X.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    request.Y.ToString(System.Globalization.CultureInfo.InvariantCulture),
                },
            AdminActionKind.Announce => new[] { request.Text },
            _ => Array.Empty<string>(),
        };
        var name = request.Action switch
        {
            AdminActionKind.Kick => "kick",
            AdminActionKind.Ban => "ban",
            AdminActionKind.Unban => "unban",
            AdminActionKind.Mute => "mute",
            AdminActionKind.Unmute => "unmute",
            AdminActionKind.Teleport => "teleport",
            AdminActionKind.Announce => "announce",
            AdminActionKind.SaveAll => "save-all",
            AdminActionKind.ReloadContent => "reload-content",
            _ => "unknown",
        };
        return new AdminCommand(name, arguments, requestedBy)
        {
            RequesterAccountId = accountId,
            AccessLevel = accessLevel,
        };
    }

    private async ValueTask SendAdminResultAsync(
        ushort errorCode,
        string message,
        CancellationToken cancellationToken)
    {
        byte[] payload;
        try
        {
            var writer = new ArrayBufferWriter<byte>(128);
            if (!MessageRegistry.TryWrite(
                    MessageIds.AdminCommandResult,
                    new CryBits.Networking.Messages.AdminCommandResult(errorCode, message),
                    writer))
            {
                return;
            }

            payload = writer.WrittenSpan.ToArray();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(exception, "Encoding the admin command result for session {SessionId} failed.", Id);
            return;
        }

        try
        {
            await _frames
                .SendAsync(MessageIds.AdminCommandResult, MessageChannel.Control, payload, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
        {
            _logger.LogDebug(exception, "Sending the admin command result for session {SessionId} failed.", Id);
        }
    }

    private static class AdminWireErrors
    {
        public static ushort CodeFor(string code) => code switch
        {
            AdminErrors.Unauthorized => 2,
            AdminErrors.NotFound or AdminErrors.UnknownCommand => 3,
            AdminErrors.Unavailable or AdminErrors.ReloadUnavailable => 4,
            AdminErrors.PersistenceFailed => 5,
            AdminErrors.SaveFailed => 6,
            AdminErrors.ReloadFailed => 7,
            AdminErrors.DevelopmentOnly => 8,
            _ => 1,
        };
    }
}
