using CryBits.Client.Commands;
using CryBits.Content.Definitions.Statuses;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Statuses;

namespace CryBits.Client.Statuses;

/// <summary>Requests cancellation of the local player's own statuses.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class StatusSender(IClientCommandConnection connection)
{
    /// <summary>Requests cancellation of one of the local player's own positive active statuses.</summary>
    /// <param name="statusId">The status definition identity to cancel.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> CancelStatusAsync(
        ContentId<StatusDefinition> statusId,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new CancelStatus(statusId), cancellationToken);
}
