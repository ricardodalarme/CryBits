using CryBits.Contracts.Modules;
using CryBits.Contracts.Trade;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Trade;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class TradeServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<InviteToTrade, TradeInviteCommand>(static c =>
                new TradeInviteCommand(c.Actor, c.Sequence, c.Command.Target))
            .ReceiveCommand<OfferTrade, TradeOfferCommand>(static c =>
                new TradeOfferCommand(c.Actor, c.Sequence, c.Command.Target, c.Command.InventorySlot, c.Command.Amount))
            .ReceiveCommand<ConfirmTrade, TradeConfirmCommand>(static c =>
                new TradeConfirmCommand(c.Actor, c.Sequence, c.Command.Target, c.Command.Version))
            .ReceiveCommand<CancelTrade, TradeCancelCommand>(static c =>
                new TradeCancelCommand(c.Actor, c.Sequence, c.Command.Target))
            .SendEvent<TradeUpdatedEvent, TradeUpdatedEvent>(ShowTrade)
            .SendEvent<TradeCommittedEvent>(static (in TradeCommittedEvent f, IEventViewer viewer) =>
                (viewer.Is(f.ParticipantA) || viewer.Is(f.ParticipantB)) && viewer.Sees(f.A) && viewer.Sees(f.B));
    }

    // Each participant receives their own side as the first one.
    private static bool ShowTrade(in TradeUpdatedEvent fact, IEventViewer viewer, out TradeUpdatedEvent shown)
    {
        var first = viewer.Is(fact.ParticipantA);
        shown = first ? fact : fact with
        {
            ParticipantA = fact.ParticipantB,
            ParticipantB = fact.ParticipantA,
            ConfirmedA = fact.ConfirmedB,
            ConfirmedB = fact.ConfirmedA,
            OffersA = fact.OffersB,
            OffersB = fact.OffersA,
            OfferCountA = fact.OfferCountB,
            OfferCountB = fact.OfferCountA,
        };
        return first || viewer.Is(fact.ParticipantB);
    }
}
