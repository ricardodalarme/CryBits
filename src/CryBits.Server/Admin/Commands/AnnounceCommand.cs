using System.Globalization;
using System.Text;
using CryBits.Content.Localization;
using CryBits.Core.Collections;
using CryBits.Core.Results;
using CryBits.Networking.Messages;
using CryBits.Server.Admin.Roles;
using CryBits.Server.Sessions;
using CryBits.Server.Zones;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Admin.Commands;

/// <summary>Shows a message to everyone in the world.</summary>
internal sealed class AnnounceCommand : AdminCommandHandler
{
    private readonly ISessionManager _sessions;
    private readonly ContentHost? _content;
    private readonly ILogger _logger;

    public AnnounceCommand(
        ISessionManager sessions,
        ContentHost? content = null,
        ILogger<AnnounceCommand>? logger = null
    )
    {
        _sessions = sessions;
        _content = content;
        _logger = logger ?? NullLogger<AnnounceCommand>.Instance;
    }

    public override string Name => "announce";

    public override AdminPermission Permission => AdminPermission.Announce;

    public override Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken) =>
        AnnounceAsync(command, cancellationToken);

    private async Task<Result<AdminResult>> AnnounceAsync(AdminCommand command, CancellationToken cancellationToken)
    {
        if (command.Arguments.Count == 0)
        {
            return Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError("Usage: announce <message>."));
        }

        var text = string.Join(' ', command.Arguments).Trim();
        if (text.Length == 0)
        {
            return Result<AdminResult>.Fail(AdminErrors.InvalidArgumentsError("An announcement message is required."));
        }

        if (text.StartsWith('@', StringComparison.Ordinal) && text.Length > 1 && _content?.Snapshot is { } content)
        {
            var localizationKey = new LocalizationKey(text[1..]);
            if (!localizationKey.IsEmpty)
            {
                // The content's fallback order ends at the key text itself, so a missing key shows the
                // key instead of a raw '@' prefix or an empty announcement.
                text = content.Localization.TryGet(localizationKey, out var localized)
                    ? localized
                    : localizationKey.Value;
            }
        }

        text = Sanitize(text);
        if (text.Length == 0 || Encoding.UTF8.GetByteCount(text) > FixedString256.Capacity)
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError(
                    $"An announcement must be 1 to {FixedString256.Capacity} UTF-8 bytes of text."
                )
            );
        }

        var sent = 0;
        var payload = new System.Buffers.ArrayBufferWriter<byte>(128);
        if (!MessageRegistry.TryWrite(MessageIds.ServerNotice, new ServerNotice(text), payload))
        {
            return Result<AdminResult>.Fail(
                AdminErrors.InvalidArgumentsError("The announcement could not be encoded.")
            );
        }

        foreach (var actor in _sessions.Sessions)
        {
            if (actor.State != SessionState.Active || actor.HasDisconnected)
            {
                continue;
            }

            try
            {
                await actor
                    .Frames.SendAsync(
                        MessageIds.ServerNotice,
                        MessageChannel.Control,
                        payload.WrittenMemory,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                sent++;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
            {
                _logger.LogDebug(exception, "Announcing to session {SessionId} failed.", actor.Id);
            }
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["delivered"] = sent.ToString(CultureInfo.InvariantCulture),
            ["message"] = text,
        };
        return Result<AdminResult>.Ok(new AdminResult($"Announced to {sent} session(s).", values));
    }

    private static string Sanitize(string text)
    {
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var character in text)
        {
            if (char.IsControl(character) || char.IsWhiteSpace(character))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }
}
