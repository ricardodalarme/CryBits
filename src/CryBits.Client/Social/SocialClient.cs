using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Social;

namespace CryBits.Client.Social;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class SocialClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState<PlayerNames>(context => new PlayerNames(context))
            .HandleEvent<InspectionNotice>(
                static (seen, events) => events.Publish(PlayerInspectedRaised.Create(events.KeyOf(seen.Viewer), seen))
            )
            .HandleClientEvent<PlayerInspectedRaised>(
                (inspected, context) => context.Window<ProfileWindow>().Read(inspected)
            )
            .HandleClientEvent<ReplicaResetRaised>((_, context) => context.Window<ProfileWindow>().ResetFromReplica());
}
