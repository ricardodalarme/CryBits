using CryBits.Client.Commands;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Trade;

namespace CryBits.Client.Trade;

/// <summary>Sends trade invitations, offers, confirmations and cancellations.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class TradeSender(IClientCommandConnection connection)
{
    /// <summary>Invites another player to trade.</summary>
    public Task<ClientCommandResult> TradeInviteAsync(
        EntityKey target,
        CancellationToken cancellationToken = default
    ) => connection.SendTargetAsync(target, static handle => new InviteToTrade(handle), cancellationToken);

    /// <summary>Accepts another player's invite.</summary>
    public Task<ClientCommandResult> TradeAcceptAsync(
        EntityKey target,
        CancellationToken cancellationToken = default
    ) => connection.SendTargetAsync(target, static handle => new AcceptTrade(handle), cancellationToken);

    /// <summary>Offers items from one inventory slot in the open trade.</summary>
    public Task<ClientCommandResult> TradeOfferAsync(
        EntityKey target,
        int inventorySlot,
        int amount,
        CancellationToken cancellationToken = default
    ) => connection.SendTargetAsync(target, handle => new OfferTrade(handle, inventorySlot, amount), cancellationToken);

    /// <summary>Confirms the local player's side of the trade.</summary>
    public Task<ClientCommandResult> TradeConfirmAsync(
        EntityKey target,
        int offerVersion = ConfirmTrade.CurrentOfferVersion,
        CancellationToken cancellationToken = default
    ) => connection.SendTargetAsync(target, handle => new ConfirmTrade(handle, offerVersion), cancellationToken);

    /// <summary>Cancels the local player's trade.</summary>
    public Task<ClientCommandResult> TradeCancelAsync(
        EntityKey target,
        CancellationToken cancellationToken = default
    ) => connection.SendTargetAsync(target, static handle => new CancelTrade(handle), cancellationToken);
}
