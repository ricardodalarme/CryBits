using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Gathering;

namespace CryBits.Client.Crafting;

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
                        GatheredRaised.Create((ulong)got.Tick.Value, events.KeyOf(got.Entity), got.Item, got.Amount)
                    )
            )
            .HandleClientEvent<GatheredRaised>((gathered, context) => context.State<GatheringState>().Read(gathered));
}
