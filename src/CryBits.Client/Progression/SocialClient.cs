using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Social;

namespace CryBits.Client.Progression;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class SocialClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client.HandleEvent<InspectionNotice>(
            static (seen, events) => events.Publish(ClientEvent.PlayerInspected(events.KeyOf(seen.Viewer), seen))
        );
}
