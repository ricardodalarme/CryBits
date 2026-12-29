using System.Globalization;
using System.Text;
using CryBits.Client.Commands;
using CryBits.Networking.Messages;

namespace CryBits.Client.Session;

/// <summary>Sends staff commands and moderation actions to the server.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class StaffSender(IClientCommandConnection connection)
{
    /// <summary>Sends an administrative command to the server; its authorization check decides the result.</summary>
    public async Task<ClientCommandResult> SendAdminCommandAsync(
        AdminActionKind action,
        string target = "",
        string text = "",
        Guid map = default,
        int x = 0,
        int y = 0,
        CancellationToken cancellationToken = default
    )
    {
        if (!connection.IsLive)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (
            Encoding.UTF8.GetByteCount(target ?? string.Empty) > 128
            || Encoding.UTF8.GetByteCount(text ?? string.Empty) > 256
        )
        {
            return ClientCommandResult.Fail("The administrative command text is too long.");
        }

        return await connection
            .SendControlAsync(
                MessageIds.AdminCommandRequest,
                new AdminCommandRequest(action, target ?? string.Empty, text ?? string.Empty, map, x, y),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>Sends a ban or mute command with an optional duration token and reason.</summary>
    /// <param name="action">The moderation action: <see cref="AdminActionKind.Ban"/>, <see cref="AdminActionKind.Unban"/>, <see cref="AdminActionKind.Mute"/> or <see cref="AdminActionKind.Unmute"/>.</param>
    /// <param name="target">The player, account, character or address.</param>
    /// <param name="reason">The reason shown to the target and in the record, or blank.</param>
    /// <param name="duration">A duration such as <c>30m</c>, <c>12h</c> or <c>3d</c>, or blank for the role default.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public async Task<ClientCommandResult> SendModerationCommandAsync(
        AdminActionKind action,
        string target,
        string reason = "",
        string duration = "",
        CancellationToken cancellationToken = default
    )
    {
        if (
            action
            is not (AdminActionKind.Ban or AdminActionKind.Unban or AdminActionKind.Mute or AdminActionKind.Unmute)
        )
        {
            return ClientCommandResult.Fail("The action is not a moderation command.");
        }

        var minutes = 0;
        if (!string.IsNullOrWhiteSpace(duration) && !TryParseDurationMinutes(duration, out minutes))
        {
            return ClientCommandResult.Fail("The duration must look like 30m, 12h or 3d.");
        }

        return await SendAdminCommandAsync(
                action,
                target,
                reason ?? string.Empty,
                Guid.Empty,
                minutes,
                0,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    private static bool TryParseDurationMinutes(string text, out int minutes)
    {
        minutes = 0;
        var token = text.Trim().ToLowerInvariant();
        if (
            token.Length < 2
            || !long.TryParse(
                token.AsSpan(0, token.Length - 1),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var amount
            )
            || amount <= 0
            || amount > 1_000_000
        )
        {
            return false;
        }

        var scale = token[^1] switch
        {
            'm' => 1L,
            'h' => 60L,
            'd' => 1440L,
            _ => 0L,
        };
        if (scale == 0 || amount > int.MaxValue / scale)
        {
            return false;
        }

        minutes = (int)(amount * scale);
        return true;
    }
}
