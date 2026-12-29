using System.Collections.Immutable;
using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Client.Screens;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Trade;

namespace CryBits.Client.Trade;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class TradeClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState(context => new ClientTradeState(context, context.State<PlayerNames>()))
            // The server puts the receiver first.
            .HandleEvent<TradeUpdatedEvent>(
                static (trade, events) =>
                    events.Publish(
                        TradeUpdatedRaised.Create(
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
                        TradeRaised.Create((ulong)trade.Tick.Value, events.KeyOf(trade.A), events.KeyOf(trade.B))
                    )
            )
            .HandleClientEvent<TradeRaised>((trade, context) => context.State<ClientTradeState>().Read(trade))
            .HandleClientEvent<TradeUpdatedRaised>(
                (updated, context) => context.State<ClientTradeState>().Read(updated)
            )
            .HandleClientEvent<ReplicaResetRaised>(
                (_, context) => context.State<ClientTradeState>().ResetFromReplica()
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
