using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Gathering;

namespace CryBits.Client.Inventory;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class GatheringClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState<GatheringState>(context => new GatheringState(context))
            .HandleEvent<GatheredEvent>(
                static (got, events) =>
                    events.Publish(
                        ClientEvent.Gathered((ulong)got.Tick.Value, events.KeyOf(got.Entity), got.Item, got.Amount)
                    )
            );
}
