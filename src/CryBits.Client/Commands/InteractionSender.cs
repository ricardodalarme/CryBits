using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Events;

namespace CryBits.Client.Commands;

/// <summary>Talks to the nearby character or object the player aims at.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class InteractionSender(IClientCommandConnection connection)
{
    /// <summary>Talks to another entity. A shop keeper answers with a shop-opened event.</summary>
    public Task<ClientCommandResult> InteractAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        connection.SendTargetAsync(target, static handle => new Interact(handle), cancellationToken);
}
