using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Client.Inventory;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class InventoryClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .HandleEvent<ItemUsedEvent>(static (_, _) => { })
            .HandleEvent<ItemEquippedEvent>(static (_, _) => { })
            .HandleEvent<ItemUnequippedEvent>(static (_, _) => { })
            .HandleEvent<ItemDroppedEvent>(static (_, _) => { })
            .HandleEvent<ItemPickedUpEvent>(
                static (picked, events) =>
                    events.Publish(ClientEvent.PickUp((ulong)picked.Tick.Value, events.KeyOf(picked.Entity)))
            );
}
