using System.Collections.Immutable;
using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Client.Screens.Shared;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Trade;

namespace CryBits.Client.Trade;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class TradeClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState<TradeState>(context => new TradeState(context, context.State<PlayerNames>()))
            // The server puts the receiver first.
            .HandleEvent<TradeUpdatedEvent>(
                static (trade, events) =>
                    events.Publish(
                        ClientEvent.TradeUpdated(
                            (ulong)trade.Tick.Value,
                            trade.ParticipantA,
                            trade.ParticipantB,
                            trade.Change,
                            trade.Version,
                            trade.ConfirmedA,
                            trade.ConfirmedB,
                            Offers(trade.OffersA, trade.OfferCountA),
                            Offers(trade.OffersB, trade.OfferCountB)
                        )
                    )
            )
            .HandleEvent<TradeCommittedEvent>(
                static (trade, events) =>
                    events.Publish(
                        ClientEvent.Trade((ulong)trade.Tick.Value, events.KeyOf(trade.A), events.KeyOf(trade.B))
                    )
            );

    private static ImmutableArray<ClientTradeOffer> Offers(TradeOfferList offers, int count)
    {
        var listed = ImmutableArray.CreateBuilder<ClientTradeOffer>();
        for (var index = 0; index < Math.Clamp(count, 0, TradeUpdatedEvent.MaxOffersPerSide); index++)
        {
            var offer = offers[index];
            listed.Add(
                new ClientTradeOffer(offer.InventorySlot, new ContentId<ItemDefinition>(offer.Item), offer.Amount)
            );
        }

        return listed.ToImmutable();
    }
}
