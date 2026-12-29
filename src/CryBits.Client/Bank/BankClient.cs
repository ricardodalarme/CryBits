using CryBits.Client.Inventory;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Bank;

namespace CryBits.Client.Bank;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class BankClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState<BankState>(context => new BankState(context))
            .HandleEvent<BankShownEvent>(
                static (shown, events) => events.Publish(BankShownRaised.Create(events.KeyOf(shown.Entity), shown))
            )
            .HandleEvent<BankClosedEvent>(
                static (closed, events) =>
                    events.Publish(BankClosedRaised.Create((ulong)closed.Tick.Value, events.KeyOf(closed.Entity)))
            )
            .HandleClientEvent<BankShownRaised>(
                (shown, context) =>
                {
                    context.State<BankState>().Read(shown);
                    if (shown.Subject == context.Player.Key)
                    {
                        context.Window<InventoryWindow>().OpenBeside();
                    }
                }
            )
            .HandleClientEvent<BankClosedRaised>((closed, context) => context.State<BankState>().Read(closed));
}
