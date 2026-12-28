using System.Buffers;
using System.Collections.Immutable;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Metrics;
using CryBits.Server.Options;
using CryBits.Server.Sessions;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Admin;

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
        ServerIngressOptions ingressOptions
    )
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
        if (_adminCommands is null)
        {
            await SendAdminResultAsync(4, "Administration is not available on this server.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var requestedBy =
            accountId == Guid.Empty
                ? "session:" + Id.Value.ToString("D", System.Globalization.CultureInfo.InvariantCulture)
                : "account:" + accountId.ToString("D", System.Globalization.CultureInfo.InvariantCulture);
        var command = BuildAdminCommand(request, requestedBy, accountId, accessLevel);
        var result = await _adminCommands.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            if (request.Action == AdminActionKind.Reports)
            {
                if (!TryReadReportsPage(result.Value, out var page))
                {
                    _logger.LogError(
                        "The staff report page of session {SessionId} could not be read from the command result.",
                        Id
                    );
                    await SendAdminResultAsync(
                            AdminWireErrors.PersistenceFailed,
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
                            AdminWireErrors.PersistenceFailed,
                            "The staff report page could not be encoded.",
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    return;
                }

                await SendAdminResultAsync(0, result.Value.Message, cancellationToken).ConfigureAwait(false);
                await SendEncodedAsync(MessageIds.AdminReportsPage, pagePayload, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            await SendAdminResultAsync(0, result.Value.Message, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await SendAdminResultAsync(
                    AdminWireErrors.CodeFor(result.Error.Code),
                    result.Error.Message,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
    }

    private static bool TryReadReportsPage(AdminResult result, out AdminReportsPage page)
    {
        page = default;
        var values = result.Values;
        if (
            !TryInt(values, "page", out var number)
            || !TryInt(values, "pageSize", out var pageSize)
            || !TryInt(values, "count", out var total)
        )
        {
            return false;
        }

        var entries = ImmutableArray.CreateBuilder<ReportEntry>();
        for (
            var index = 0;
            values.ContainsKey(
                "report." + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".number"
            );
            index++
        )
        {
            var key = "report." + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (
                !values.TryGetValue(key + ".number", out var rawNumber)
                || !long.TryParse(
                    rawNumber,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var entryNumber
                )
                || !values.TryGetValue(key + ".target", out var target)
                || !values.TryGetValue(key + ".reason", out var reason)
                || !values.TryGetValue(key + ".reportedBy", out var reportedBy)
                || !values.TryGetValue(key + ".reportedAt", out var rawAt)
                || !long.TryParse(
                    rawAt,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var reportedAt
                )
            )
            {
                return false;
            }

            entries.Add(new ReportEntry(entryNumber, target, reason, reportedBy, reportedAt));
        }

        page = new AdminReportsPage(0, number, pageSize, total, entries.ToImmutable());
        return true;

        static bool TryInt(IReadOnlyDictionary<string, string> source, string key, out int value)
        {
            value = 0;
            return source.TryGetValue(key, out var text)
                && int.TryParse(
                    text,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out value
                );
        }
    }

    private static AdminCommand BuildAdminCommand(
        AdminCommandRequest request,
        string requestedBy,
        Guid accountId,
        byte accessLevel
    )
    {
        var arguments = request.Action switch
        {
            AdminActionKind.Kick => string.IsNullOrEmpty(request.Text)
                ? [request.Target]
                : [request.Target, request.Text],
            AdminActionKind.Ban or AdminActionKind.Mute => ModerationArguments(request),
            AdminActionKind.Unban or AdminActionKind.Unmute or AdminActionKind.RevokeRole => [request.Target],
            AdminActionKind.Report or AdminActionKind.AssignRole => [request.Target, request.Text],
            AdminActionKind.Teleport =>
            [
                request.Target,
                request.Map.ToString("D", System.Globalization.CultureInfo.InvariantCulture),
                request.X.ToString(System.Globalization.CultureInfo.InvariantCulture),
                request.Y.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ],
            AdminActionKind.Announce => [request.Text],
            AdminActionKind.Reports when request.X > 0 && request.Y > 0 =>
            [
                request.X.ToString(System.Globalization.CultureInfo.InvariantCulture),
                request.Y.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ],
            AdminActionKind.Reports when request.X > 0 =>
            [
                request.X.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ],
            _ => [],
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
            AdminActionKind.Report => "report",
            AdminActionKind.Reports => "reports",
            AdminActionKind.AssignRole => "assign-role",
            AdminActionKind.RevokeRole => "revoke-role",
            _ => "unknown",
        };
        return new AdminCommand(name, arguments, requestedBy)
        {
            RequesterAccountId = accountId,
            AccessLevel = accessLevel,
        };
    }

    private static string[] ModerationArguments(AdminCommandRequest request)
    {
        var arguments = new List<string>(3) { request.Target };
        if (request.X > 0)
        {
            arguments.Add(DurationToken(request.X));
        }

        if (!string.IsNullOrEmpty(request.Text))
        {
            arguments.Add(request.Text);
        }

        return [.. arguments];
    }

    private static string DurationToken(int minutes)
    {
        if (minutes % 1440 == 0)
        {
            return (minutes / 1440).ToString(System.Globalization.CultureInfo.InvariantCulture) + "d";
        }

        if (minutes % 60 == 0)
        {
            return (minutes / 60).ToString(System.Globalization.CultureInfo.InvariantCulture) + "h";
        }

        return minutes.ToString(System.Globalization.CultureInfo.InvariantCulture) + "m";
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

    private static class AdminWireErrors
    {
        /// <summary>The code a request that needs a second member of staff answers with.</summary>
        public const ushort ApprovalPending = 11;

        /// <summary>The code a failed persistence read or write answers with.</summary>
        public const ushort PersistenceFailed = 5;

        public static ushort CodeFor(string code) =>
            code switch
            {
                AdminErrors.Unauthorized => 2,
                AdminErrors.NotFound or AdminErrors.UnknownCommand => 3,
                AdminErrors.Unavailable or AdminErrors.ReloadUnavailable => 4,
                AdminErrors.PersistenceFailed => PersistenceFailed,
                AdminErrors.SaveFailed => 6,
                AdminErrors.ReloadFailed => 7,
                AdminErrors.DevelopmentOnly => 8,
                AdminErrors.RateLimited => 9,
                AdminErrors.LimitExceeded => 10,
                AdminErrors.ApprovalPending => ApprovalPending,
                _ => 1,
            };
    }
}
