using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class TradeModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddCommand<InviteToTrade>()
            .AddCommand<AcceptTrade>()
            .AddCommand<OfferTrade>()
            .AddCommand<ConfirmTrade>()
            .AddCommand<CancelTrade>()
            .AddEvent<TradeUpdatedEvent>()
            .AddEvent<TradeCommittedEvent>()
            .AddRefusal(CommandRejectionReason.Trading, "Not while you are trading.");
    }
}
