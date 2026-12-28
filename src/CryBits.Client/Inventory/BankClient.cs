using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Bank;

namespace CryBits.Client.Inventory;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class BankClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState<BankState>(context => new BankState(context))
            .HandleEvent<BankShownEvent>(
                static (shown, events) => events.Publish(ClientEvent.BankShown(events.KeyOf(shown.Entity), shown))
            )
            .HandleEvent<BankClosedEvent>(
                static (closed, events) =>
                    events.Publish(ClientEvent.BankClosed((ulong)closed.Tick.Value, events.KeyOf(closed.Entity)))
            );
}
