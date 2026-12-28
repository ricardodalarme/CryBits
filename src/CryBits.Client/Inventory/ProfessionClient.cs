using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Professions;

namespace CryBits.Client.Inventory;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class ProfessionClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client.HandleEvent<ProfessionLevelEvent>(
            static (up, events) =>
                events.Publish(
                    ClientEvent.ProfessionLevel((ulong)up.Tick.Value, events.KeyOf(up.Entity), up.Profession, up.Level)
                )
        );
}
