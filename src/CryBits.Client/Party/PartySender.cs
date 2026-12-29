using CryBits.Client.Commands;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Party;

namespace CryBits.Client.Party;

/// <summary>Sends party invitations, acceptances and leaves.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class PartySender(IClientCommandConnection connection)
{
    /// <summary>Invites another player into the local player's party.</summary>
    /// <param name="target">The player to invite.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a party event or a refusal.</returns>
    public Task<ClientCommandResult> PartyInviteAsync(
        EntityKey target,
        CancellationToken cancellationToken = default
    ) => connection.SendTargetAsync(target, static handle => new InviteToParty(handle), cancellationToken);

    /// <summary>Accepts a party invitation from another player.</summary>
    /// <param name="leader">The player that sent the invitation.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a party event or a refusal.</returns>
    public Task<ClientCommandResult> PartyAcceptAsync(
        EntityKey leader,
        CancellationToken cancellationToken = default
    ) => connection.SendTargetAsync(leader, static handle => new AcceptParty(handle), cancellationToken);

    /// <summary>Leaves the local player's party.</summary>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a party event or a refusal.</returns>
    public Task<ClientCommandResult> PartyLeaveAsync(CancellationToken cancellationToken = default) =>
        connection.SendModuleCommandAsync(new LeaveParty(), cancellationToken);
}
